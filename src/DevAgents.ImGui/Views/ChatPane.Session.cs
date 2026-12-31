// -----------------------------------------------------------------------
// <copyright file="ChatPane.Session.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class ChatPane
{
    private ChatMessage? _reader;

    private int _sessionId;

    private bool _expanded;

    private bool _editor;

    public bool Expanded
    {
        get
        {
            return _expanded || _editor || _reader is not null || _preview is not null;
        }

        set
        {
            _expanded = value;
            _editor = false;
            _reader = null;
            _preview = null;
        }
    }

    public bool CloseReader()
    {
        if (_reader is null && !_editor && _preview is null)
        {
            return false;
        }

        _focus = _editor;
        _editor = false;
        _reader = null;
        _preview = null;
        return true;
    }

    private static (string Label, string Hint, Glyph Icon) ModeInfo(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.Ask => ("Ask", "Read-only Q&A for this scope", Glyph.Chat),
            ChatModeId.RecentDigest => ("Recent Digest", "Local activity, tasks & approvals", Glyph.History),
            ChatModeId.BacklogTriage => ("Backlog Triage", "Prioritize open Issues and Tasks", Glyph.Tasks),
            ChatModeId.PlanProject => ("Plan a Project", "Choose destination and review starter files", Glyph.NewFolder),
            ChatModeId.DraftIssue => ("Draft Issue", "Prepare a proposal for review", Glyph.Draft),
            ChatModeId.SummarizeFindings => ("Summarize Findings", "Review findings and next steps", Glyph.Findings),
            ChatModeId.AuditSettings => ("Audit Settings", "Check inherited and overridden settings", Glyph.Tune),
            ChatModeId.AuditSetup => ("Audit Setup", "Check project configuration", Glyph.Setup),
            ChatModeId.AuditBranch => ("Audit Branch", "Inspect branch changes", Glyph.Audit),
            ChatModeId.ExplainBlockers => ("Explain Blockers", "Understand what is blocking progress", Glyph.Failure),
            ChatModeId.ClarifyPreparation => ("Clarify Preparation", "Review the proposed task breakdown", Glyph.Question),
            ChatModeId.AnalyzeIssueDefinition => ("Analyze Issue", "Check scope and acceptance criteria", Glyph.Analyze),
            ChatModeId.FollowUpIssue => ("Follow Up", "Continue the issue discussion", Glyph.FollowUp),
            ChatModeId.ReviseTask => ("Revise Task", "Adjust the task and its requirements", Glyph.Revise),
            _ => (mode.ToString(), "Use this mode for the next message", Glyph.Chat),
        };
    }

    private string Title(Conversation session)
    {
        return session.Context switch
        {
            { IssueId: { } issue, } => $"Issue #{issue} Chat",
            { TaskId: { } task, } => $"Task &{task} Chat",
            { PreparationId: not null, } => "Preparation Chat",
            { ReviewId: { } review, } => $"Review !{review} Chat",
            _ when navigation.Current.Tab != ChatTabKind.Issues => $"{navigation.Current.Tab} Chat",
            null => "DevAgents Chat",
            _ => "Project Chat",
        };
    }

    private void Header(Conversation session)
    {
        var scale = ui.Scale;
        var origin = Gui.GetCursorPos();
        var width = Gui.GetContentRegionAvail().X;
        var canClose = session.Active && (session.Modes.Count > 1 || session.Messages.Count > 0);
        var controls = canClose ? 96 : 64;
        using var line = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 6) * scale);
        var title = Title(session);
        using (var clip = ImGuiRaii.Child("Title", new Vector2(width - (controls * scale), 30 * scale),
            ImGuiChildFlags.None, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (clip)
            {
                Gui.SetCursorPosY(4 * scale);
                ui.Heading(title);
            }
        }

        if (!session.Active && !Expanded && !Gui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows)
            && !Gui.GetIO().NavVisible)
        {
            Gui.Dummy(new Vector2(0, 2 * scale));
            return;
        }

        Gui.SameLine(origin.X + width - ((controls - 4) * scale));
        if (ui.IconButton(Expanded ? Glyph.Collapse : Glyph.Expand, Expanded ? "Collapse" : "Expand", tint: ui.Muted))
        {
            Expanded = !Expanded;
        }

        Gui.SameLine();
        if (ui.IconButton(Glyph.Refresh, "Reload", !model.Busy && !session.Reading, ui.Muted))
        {
            model.Refresh(session);
        }

        if (canClose)
        {
            Gui.SameLine();
            if (ui.IconButton(session.Messages.Count > 0 ? Glyph.Check : Glyph.Close, session.Messages.Count > 0 ? "Finish" : "Close",
                !model.Busy && session.Sending is null && !model.Dictating && !session.Reading && !jobs.Busy("Attachment")
                && session.Pending.Count == 0, ui.Muted))
            {
                model.Clear(session);
            }
        }

        if (session.Active)
        {
            var mode = ModeInfo(session.Mode);
            ui.Chip(mode.Label, mode.Icon, ui.Accent);
        }

        Gui.Dummy(new Vector2(0, 2 * scale));
    }

    private void Launcher(Conversation session)
    {
        Gui.SetCursorPosY(Gui.GetCursorPosY() + (12 * ui.Scale));
        using var rail = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Panel);
        using var cards = ImGuiRaii.Child("Launcher", Vector2.Zero);
        if (!cards)
        {
            return;
        }

        var blockers = model.PrioritizeBlockers();
        foreach (var preset in session.Modes.OrderByDescending(m => blockers && m.Id == ChatModeId.ExplainBlockers)
            .ThenByDescending(m => m.ShowAsQuickPreset).ThenByDescending(m => m.IsDefault))
        {
            var (label, hint, icon) = ModeInfo(preset.Id);
            var instant = preset.InputRequirement != ChatModeInputRequirement.Required;
            if (!ui.Card(label, hint, icon, !model.Busy && !session.Reading, instant,
                preset.ExecutionKind == ChatModeExecutionKind.Deterministic))
            {
                continue;
            }

            session.Mode = preset.Id;
            session.Started = true;
            if (preset.ShowAsQuickPreset && instant && session.Draft.Length == 0 && session.Images.Count == 0)
            {
                model.Send(session);
            }
            else
            {
                _focus = true;
            }
        }
    }
}