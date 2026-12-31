// -----------------------------------------------------------------------
// <copyright file="ChatPane.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed partial class ChatPane(Widgets ui, ChatModel model, DesktopWindow window, UiJobs jobs, ProjectPlanner planner,
    Navigation navigation, RenderScheduler scheduler)
{
    private bool _focus;

    public void FocusEditor()
    {
        if (model.Current is not { } session)
        {
            return;
        }

        session.Started = true;
        _focus = true;
    }

    public void Draw()
    {
        model.Select();
        if (model.Current is not { } session)
        {
            ui.Hint("Chat is waiting for the selected item to be indexed.");
            return;
        }

        using var id = ImGuiRaii.ID(model.SessionId);
        if (_sessionId != model.SessionId)
        {
            _sessionId = model.SessionId;
            _reader = null;
            _preview = null;
            _editor = false;
            _focus = false;
        }

        if (_reader is { } message)
        {
            Reader(message);
            return;
        }

        if (_preview is { } attachment)
        {
            ImageReader(attachment);
            return;
        }

        Header(session);
        if (!session.Active)
        {
            Launcher(session);
            return;
        }

        var scale = ui.Scale;
        var extra = (session.Mode == ChatModeId.PlanProject ? 180 : 0) + (session.Revision is null ? 0 : 36)
            + (session.NeedsBranch ? 36 : 0) + (session.Images.Count > 0 ? 85 : 0)
            + (session.Stopped ? 36 : 0);
        var height = session.Sending is not null ? 48 : Math.Clamp(48 + (session.Draft.Count(c => c == '\n') * 18), 48, 190);
        if (!_editor)
        {
            var space = Math.Max(60 * scale, Gui.GetContentRegionAvail().Y - ((72 + height + extra) * scale));
            using var history = ImGuiRaii.Child("History", new Vector2(0, space));
            if (history)
            {
                History(session);
            }
        }

        if (session.Mode == ChatModeId.PlanProject)
        {
            planner.Draw(session);
        }

        Composer(session, height);
    }

    private void History(Conversation session)
    {
        var scroll = Gui.GetScrollY();
        var end = Gui.GetScrollMaxY();
        if (Gui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) && Gui.GetIO().MouseWheel > 0)
        {
            session.Follow = false;
        }
        else if (scroll < session.LastScroll && end > scroll + 4 && Gui.IsMouseDown(ImGuiMouseButton.Left))
        {
            session.Follow = false;
        }
        else if (scroll > session.LastScroll && scroll >= end - 4)
        {
            session.Follow = true;
        }

        session.LastScroll = scroll;
        using var gap = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(6, 6) * ui.Scale);
        foreach (var message in session.Messages)
        {
            using var id = ImGuiRaii.ID(message.Id.ToString());
            Message(message);
            if (message == session.Messages[^1] && session.Sending is null)
            {
                Choices(session, message);
                planner.Review(session, message);
            }
        }

        if (session.Sending is { } sending)
        {
            if (session.Draft.Length > 0)
            {
                Owner(sending, "");
            }
            else
            {
                ui.Chip(ModeInfo(session.Mode).Label, Glyph.Bolt, ui.Accent);
            }

            Agent(null, session.Preview);
        }

        foreach (var decision in session.Pending)
        {
            using var id = ImGuiRaii.ID(decision.Id.ToString());
            ui.Heading(decision.Title, 16);
            ui.Hint(decision.Destination);
            ui.Markdown(decision.Id.ToString(), decision.Markdown);
            ui.Hint(decision.Diagnostic);
            if (ui.Action(decision.CanRetry() ? "Retry" : "Approve", !model.Busy))
            {
                model.Decide(session, decision, true);
            }

            if (!decision.CanRetry())
            {
                Gui.SameLine();
                if (ui.Action("Reject", !model.Busy))
                {
                    model.Decide(session, decision, false);
                }

                Gui.SameLine();
                if (ui.Action("Revise", !model.Busy && session.Context is not null))
                {
                    session.Revision = decision;
                    _focus = true;
                }
            }
        }

        if (session.Follow)
        {
            Gui.SetScrollHereY(1);

            // ImGui applies the scroll target at the next BeginChild, including after the last token.
            var height = Gui.GetCursorPosY();
            if (session.FollowHeight != height)
            {
                session.FollowHeight = height;
                scheduler.RequestFrame();
            }
        }
        else if (scroll < end - 4)
        {
            var cursor = Gui.GetCursorScreenPos();
            var size = Gui.GetWindowSize();
            Gui.SetCursorScreenPos(Gui.GetWindowPos() + new Vector2((size.X / 2) - (57 * ui.Scale), size.Y - (34 * ui.Scale)));
            using var font = ImGuiRaii.Font(Gui.GetFont(), 13 * ui.Scale);
            if (ui.Action("Jump to latest", active: true))
            {
                session.Follow = true;
                Gui.SetScrollY(end);
            }

            Gui.SetCursorScreenPos(cursor);
            Gui.Dummy(Vector2.Zero);
        }
    }

    private void Choices(Conversation session, ChatMessage message)
    {
        if (message.SuggestedModeSwitch is { } suggestion)
        {
            ui.Hint(suggestion.Reason);
            if (ui.Action($"Switch to {suggestion.TargetMode}", !model.Busy))
            {
                session.Mode = suggestion.TargetMode;
                session.Started = true;
                _focus = true;
                session.Draft += suggestion.SuggestedPrompt;
                session.EditorId++;
            }
        }

        if (message.Questions is not { Count: > 0, } questions || session.Sending is not null)
        {
            return;
        }

        if (session.Answers?.MessageId != message.Id)
        {
            session.Answers = new(message.Id, questions);
        }

        Questions(session, session.Answers, questions.Count);
    }

    private void Questions(Conversation session, QuestionAnswers answers, int count)
    {
        using var disabled = ImGuiRaii.Disabled(model.Busy || model.Dictating || session.Reading);
        if (count > 1)
        {
            if (ui.IconButton(Glyph.Back, "Previous question", answers.Page > 0))
            {
                answers.Page--;
            }

            Gui.SameLine();
            ui.Hint($"Question {answers.Page + 1} of {count}");
            Gui.SameLine();
            if (ui.IconButton(Glyph.Forward, "Next question", answers.Page + 1 < count))
            {
                answers.Page++;
            }
        }

        var question = answers.Current;
        using var id = ImGuiRaii.ID(question.Id);
        ui.Heading(question.Prompt, 14);
        if (question.AllowMultiple)
        {
            ui.Hint("Select all that apply");
        }

        for (var i = 0; i < question.Options.Count; i++)
        {
            using var index = ImGuiRaii.ID(i);
            var option = question.Options[i];
            var selected = answers.Selected(i);
            if (ui.Check("##choice", ref selected))
            {
                answers.Toggle(i);
            }

            Gui.SameLine();
            if (Gui.Selectable(option.Label, answers.Selected(i)))
            {
                answers.Toggle(i);
            }

            if (option.IsRecommended)
            {
                ui.Chip("Recommended", Glyph.Check, Widgets.Color(0x11856e));
            }

            ui.Hint(option.Description);
        }

        if (question.AllowCustomAnswer)
        {
            var other = answers.Custom;
            Gui.SetNextItemWidth(-1);
            if (Gui.InputTextWithHint("##custom", "Other answer…", ref other, 4096))
            {
                answers.Custom = other;
            }
        }

        var missing = Enumerable.Range(0, count).FirstOrDefault(i => !answers.Answered(i), -1);
        if (missing >= 0)
        {
            if (count > 1 && ui.Action("Next unanswered", answers.Answered(answers.Page)))
            {
                answers.Page = missing;
            }

            return;
        }

        if (!ui.Action("Submit answers", !jobs.Busy("Attachment"), true))
        {
            return;
        }

        session.Draft = string.IsNullOrWhiteSpace(session.Draft)
            ? answers.BuildText() : session.Draft + Environment.NewLine + answers.BuildText();
        session.EditorId++;
        model.Send(session);
    }
}