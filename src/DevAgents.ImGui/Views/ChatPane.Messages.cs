// -----------------------------------------------------------------------
// <copyright file="ChatPane.Messages.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Views;

internal sealed partial class ChatPane
{
    private void Message(ChatMessage message)
    {
        if (message.ActionEvent is { } action)
        {
            ui.Chip(action.Kind.ToString(), Glyph.Activity, ui.Accent);
            ui.Wrap(action.Summary);
            ui.Hint(action.TargetLabel);
            return;
        }

        if (message.IsPresetTrigger)
        {
            var mode = ModeInfo(message.ModeId ?? ChatModeId.Ask);
            ui.Chip(mode.Label, mode.Icon, Widgets.Color(0x128a80));
            return;
        }

        if (string.Equals(message.Author, "Owner", StringComparison.OrdinalIgnoreCase))
        {
            Owner(message.Text, $"{message.At.LocalDateTime:t}");
            return;
        }

        Agent(message, message.Text);
    }

    private void Owner(string text, string time)
    {
        var scale = ui.Scale;
        var width = Gui.GetContentRegionAvail().X;
        var bubble = Math.Clamp(Gui.CalcTextSize(text).X + (25 * scale), 40 * scale, Math.Max(40 * scale, width * 0.82f));
        var left = Gui.GetCursorPosX() + width - bubble - (32 * scale);
        Gui.SetCursorPosX(left);
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(11, 8) * scale))
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.ChildRounding, 12 * scale))
        using (ImGuiRaii.StyleColor(ImGuiCol.ChildBg, Vector4.Lerp(ui.Panel, ui.Accent, 0.11f)))
        using (var panel = ImGuiRaii.Child("Owner", new Vector2(bubble, 0),
            ImGuiChildFlags.AlwaysUseWindowPadding | ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize))
        {
            if (panel)
            {
                ui.Wrap(text);
            }
        }

        Gui.SameLine(0, 8 * scale);
        ui.Avatar(Glyph.User, ui.Accent, "You");
        if (time.Length == 0)
        {
            return;
        }

        Gui.SetCursorPosX(Math.Max(0, left + bubble - (84 * scale)));
        Metadata(text, time, false);
    }

    private void Agent(ChatMessage? message, string? text)
    {
        var scale = ui.Scale;
        var icon = message?.Runtime switch
        {
            RuntimeKind.Codex => Glyph.Knot,
            RuntimeKind.ClaudeCode => Glyph.Burst,
            RuntimeKind.Gemini or RuntimeKind.Antigravity => Glyph.Sparkle,
            _ when message?.Author == "Harness" => Glyph.Bolt,
            _ => Glyph.Agent,
        };
        var local = icon == Glyph.Bolt;
        var tint = local ? Widgets.Color(0x128a80) : Widgets.Color(0x8264d4);
        ui.Avatar(icon, tint, message?.Runtime?.ToString() ?? message?.Author ?? "Agent");
        Gui.SameLine(0, 8 * scale);
        var left = Gui.GetCursorPosX();
        var width = Gui.GetContentRegionAvail().X;
        var limited = message is not null && (text?.Length >= 480 || text?.Count(c => c == '\n') >= 9);
        var key = message?.Id.ToString() ?? "preview";
        using (ImGuiRaii.StyleColor(ImGuiCol.ChildBg, ui.Rail))
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(11, 9) * scale))
        using (ImGuiRaii.StyleVar(ImGuiStyleVar.ChildRounding, 11 * scale))
        {
            if (limited)
            {
                Gui.SetNextWindowSizeConstraints(new Vector2(width, 32 * scale), new Vector2(width, 220 * scale));
            }

            using var card = ImGuiRaii.Child("Response", new Vector2(width, 0),
                ImGuiChildFlags.Borders | ImGuiChildFlags.AutoResizeY | ImGuiChildFlags.AlwaysAutoResize,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
            if (card)
            {
                if (string.IsNullOrEmpty(text))
                {
                    ui.Hint("Thinking…");
                }
                else
                {
                    ui.Markdown(key, text);
                }
            }
        }

        if (message is null)
        {
            return;
        }

        Gui.SetCursorPosX(left);
        if (limited || message.Questions is { Count: > 0, })
        {
            using var small = ImGuiRaii.Font(Gui.GetFont(), 13 * scale);
            if (Gui.Button("Read full message", new Vector2(width, 28 * scale)))
            {
                _reader = message;
            }

            Gui.SetCursorPosX(left);
        }

        var name = message.ModelId ?? message.Runtime?.ToString() ?? (local ? "Local" : message.Author);
        var tokens = message.TokenUsage?.EffectiveTotal is { } total ? $"   ·   {total:N0} tokens" : "";
        if (!Metadata(message.Text, $"{name}   ·   {message.At.LocalDateTime:t}{tokens}", true))
        {
            return;
        }

        _reader = message;
    }

    private bool Metadata(string text, string label, bool expand)
    {
        var scale = ui.Scale;
        var start = Gui.GetCursorPos();
        var space = Gui.GetContentRegionAvail().X;
        using var small = ImGuiRaii.Font(Gui.GetFont(), 12 * scale);
        var draw = Gui.GetWindowDrawList();
        var at = Gui.GetCursorScreenPos();
        var width = expand ? Math.Max(1, space - (64 * scale)) : 50 * scale;
        draw.PushClipRect(at, at + new Vector2(width, 26 * scale), true);
        draw.AddText(at + new Vector2(0, 7 * scale), Gui.GetColorU32(ui.Muted), label);
        draw.PopClipRect();
        Gui.SetCursorPosX(start.X + width);
        if (ui.IconButton(Glyph.Copy, "Copy Markdown", tint: ui.Muted))
        {
            Gui.SetClipboardText(text);
        }

        if (!expand)
        {
            return false;
        }

        Gui.SameLine(0, 2 * scale);
        return ui.IconButton(Glyph.Expand, "Read full message", tint: ui.Muted);
    }

    private void Reader(ChatMessage message)
    {
        var width = Gui.GetContentRegionAvail().X;
        var column = Math.Min(width, 910 * ui.Scale);
        Gui.SetCursorPosX(Gui.GetCursorPosX() + ((width - column) / 2));
        using var reader = ImGuiRaii.Child("Reading column", new Vector2(column, 0));
        if (!reader)
        {
            return;
        }

        if (ui.IconButton(Glyph.Back, "Back to chat (Esc)"))
        {
            CloseReader();
        }

        Gui.SameLine();
        ui.Heading("Message", 18);
        Gui.SameLine();
        if (ui.IconButton(Glyph.Copy, "Copy Markdown"))
        {
            Gui.SetClipboardText(message.Text);
        }

        var name = message.Author == "Harness" ? "Local" : message.ModelId ?? message.Author;
        ui.Hint($"{name}   ·   {message.At.LocalDateTime:g}   {message.ReasoningEffort}");
        Gui.Separator();
        using var content = ImGuiRaii.Child("Reader", Vector2.Zero);
        if (!content)
        {
            return;
        }

        ui.Markdown($"read-{message.Id}", message.Text);
    }
}