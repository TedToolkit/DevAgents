// -----------------------------------------------------------------------
// <copyright file="ChatPane.Composer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class ChatPane
{
    private void Composer(Conversation session, int height)
    {
        var scale = ui.Scale;
        if (session.Stopped)
        {
            ui.Hint("Response stopped");
            Gui.SameLine();
            if (ui.Action("Continue", !model.Busy && !session.Reading))
            {
                model.Send(session);
            }

            Gui.SameLine();
            if (ui.IconButton(Glyph.Close, "Dismiss"))
            {
                session.Stopped = false;
            }
        }

        if (session.Revision is not null && ui.Action("Cancel revision"))
        {
            session.Revision = null;
        }

        if (session.Images.Count > 0)
        {
            Attachments(session);
        }

        if (session.NeedsBranch)
        {
            model.LoadBranches(session);
            Gui.SetNextItemWidth(-1);
            if (session.Branches is { Length: > 0, } branches)
            {
                ui.Choice("##branch", session.Branch, branches, value => session.Branch = value);
            }
            else
            {
                var branch = session.Branch;
                Gui.InputTextWithHint("##branch", "Target branch", ref branch, 512);
                session.Branch = branch;
            }
        }

        var input = _editor ? Math.Max(48 * scale, Gui.GetContentRegionAvail().Y - (62 * scale)) : height * scale;
        var start = Gui.GetCursorScreenPos();
        var end = start + new Vector2(Gui.GetContentRegionAvail().X, input + (60 * scale));
        var draw = Gui.GetWindowDrawList();
        draw.AddRectFilled(start, end, Gui.GetColorU32(ui.Rail), 12 * scale);
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(9, 8) * scale);
        using var background = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        using var box = ImGuiRaii.Child("Composer", end - start, ImGuiChildFlags.AlwaysUseWindowPadding,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!box)
        {
            return;
        }

        using (ImGuiRaii.StyleColor(ImGuiCol.FrameBg, Vector4.Zero))
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(5, 3) * scale))
        using (ImGuiRaii.Disabled(session.Sending is not null))
        {
            if (_focus)
            {
                Gui.SetKeyboardFocusHere();
                _focus = false;
            }

            var at = Gui.GetCursorScreenPos();
            var waiting = session.Sending is not null;
            var draft = waiting ? "" : session.Draft;
            var editor = waiting ? "##waiting" : $"##draft{session.EditorId}";
            Gui.InputTextMultiline(editor, ref draft, 65536, new Vector2(-1, input));
            if (!waiting)
            {
                session.Draft = draft;
            }

            window.EditorFocused = Gui.IsItemActive();
            var preedit = window.EditorFocused ? window.Preedit : "";
            if (draft.Length == 0 && preedit.Length == 0 && session.Sending is null)
            {
                var placeholder = session.Mode == ChatModeId.Ask ? "Ask a question…" : "Write a message…";
                if (session.Revision is not null)
                {
                    placeholder = "Describe your changes…";
                }

                Gui.GetWindowDrawList().AddText(at + (new Vector2(5, 3) * scale), Gui.GetColorU32(ui.Muted), placeholder);
            }

            if (preedit.Length > 0)
            {
                Gui.SetTooltip(preedit);
            }
        }

        var focus = window.EditorFocused;
        var border = focus ? Gui.GetColorU32(ui.Accent) : Gui.GetColorU32(ImGuiCol.Border);
        draw.AddRect(start, end, border, 12 * scale, ImDrawFlags.None, (focus ? 1.5f : 1) * scale);
        Actions(session);
    }

    private void Actions(Conversation session)
    {
        var scale = ui.Scale;
        var right = Gui.GetCursorPosX() + Gui.GetContentRegionAvail().X;
        var enabled = !model.Busy && session.Sending is null && !model.Dictating && !jobs.Busy("Attachment") && !session.Reading;
        using var rounded = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameRounding, 14 * scale);
        var acceptsImages = session.Mode is ChatModeId.Ask or ChatModeId.BacklogTriage
            || (session.Context is not null && session.Mode == ChatModeId.SummarizeFindings);
        if (ui.IconButton(Glyph.Add, "Attach image", enabled && acceptsImages, ui.Muted))
        {
            PickImage(session, []);
        }

        if (enabled && acceptsImages && window.Drops.Count > 0)
        {
            var min = Gui.GetWindowPos();
            var max = min + Gui.GetWindowSize();
            var paths = window.Drops.Where(d => d.Position.X >= min.X && d.Position.Y >= min.Y
                && d.Position.X <= max.X && d.Position.Y <= max.Y).Select(d => d.Path).ToArray();
            if (paths.Length > 0)
            {
                PickImage(session, paths);
            }
        }

        Gui.SameLine();
        if (ui.IconButton(_editor ? Glyph.Collapse : Glyph.Expand, _editor ? "Collapse editor" : "Expand editor", tint: ui.Muted))
        {
            _editor = !_editor;
            _focus = true;
        }

        if (model.HasDictation)
        {
            Gui.SameLine(right - (63 * scale));
            var microphone = model.Dictating ? Glyph.Check : Glyph.Microphone;
            if (ui.IconButton(microphone, model.Dictating ? "Done" : "Dictate", !model.Busy, ui.Muted))
            {
                model.Dictate(session);
            }
        }

        Gui.SameLine(right - (28 * scale));
        if (session.Sending is not null)
        {
            if (ui.IconButton(Glyph.Stop, "Stop response", tint: Widgets.Color(0xc53848), primary: true))
            {
                model.Stop();
            }

            return;
        }

        var canSend = enabled && (session.Mode != ChatModeId.PlanProject || session.Destination is not null)
            && (!string.IsNullOrWhiteSpace(session.Draft) || session.Modes.Any(m => m.Id == session.Mode
                && m.InputRequirement != ChatModeInputRequirement.Required));
        var send = ui.IconButton(Glyph.Send, "Send (Enter)  ·  Shift + Enter for a new line", canSend, primary: true);
        if (!send && !(window.Submit && window.EditorFocused && canSend))
        {
            return;
        }

        _editor = false;
        model.Send(session);
    }
}