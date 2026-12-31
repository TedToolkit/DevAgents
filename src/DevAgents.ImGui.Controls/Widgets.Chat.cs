// -----------------------------------------------------------------------
// <copyright file="Widgets.Chat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Numerics;

using Hexa.NET.ImGui;

using TedToolkit.Hexa.Raii;

namespace DevAgents.ImGui.Controls;

public sealed partial class Widgets
{
    public void Chip(string text, Glyph icon, Vector4 color)
    {
        using var font = ImGuiRaii.Font(_bold, 12 * Scale);
        var at = Gui.GetCursorScreenPos();
        var draw = Gui.GetWindowDrawList();
        var width = Math.Min(Gui.GetContentRegionAvail().X, Gui.CalcTextSize(text).X + (35 * Scale));
        var size = new Vector2(Math.Max(1, width), 23 * Scale);
        draw.AddRectFilled(at, at + size, Pack(Vector4.Lerp(Panel, color, 0.09f)), 11 * Scale);
        draw.PushClipRect(at, at + size, true);
        Icon(icon, at + (new Vector2(8, 5) * Scale), color, 13);
        draw.AddText(at + (new Vector2(26, 5) * Scale), Pack(color), text);
        draw.PopClipRect();
        Gui.Dummy(size);
    }

    public void Avatar(Glyph symbol, Vector4 color, string tooltip)
    {
        var at = Gui.GetCursorScreenPos();
        var draw = Gui.GetWindowDrawList();
        var center = at + (new Vector2(12) * Scale);
        draw.AddCircleFilled(center, 12 * Scale, Pack(Vector4.Lerp(Panel, color, 0.1f)), 32);
        draw.AddCircle(center, 12 * Scale, Pack(Vector4.Lerp(Panel, color, 0.3f)), 32);
        Icon(symbol, at + (new Vector2(5) * Scale), color, 14);
        Gui.Dummy(new Vector2(24) * Scale);
        if (!Gui.IsItemHovered())
        {
            return;
        }

        Gui.SetTooltip(tooltip);
    }

    public bool ActivityRow(string project, string role, string action, Glyph symbol, Vector4 tint, string age,
        string title, string? detail, bool unread, bool navigable)
    {
        var at = Gui.GetCursorScreenPos();
        var size = new Vector2(Gui.GetContentRegionAvail().X, 66 * Scale);
        using var round = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameRounding, 9 * Scale);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.Button, Rail);
        var hit = Gui.Button("##activity", size);
        if (!Gui.IsItemVisible())
        {
            return hit;
        }

        var draw = Gui.GetWindowDrawList();
        draw.AddRect(at, at + size, Gui.GetColorU32(ImGuiCol.Border), 9 * Scale);
        var x = at.X + (11 * Scale);
        var right = at.X + size.X - (12 * Scale);
        if (navigable)
        {
            Icon(Glyph.Chevron, new Vector2(right - (12 * Scale), at.Y + (28 * Scale)), Muted, 12);
            right -= 21 * Scale;
        }

        using (ImGuiRaii.Font(Gui.GetFont(), 11.5f * Scale))
        {
            var time = right - Gui.CalcTextSize(age).X;
            draw.AddText(new Vector2(time, at.Y + (13 * Scale)), Pack(Muted), age);
            draw.PushClipRect(at, new Vector2(time - (5 * Scale), at.Y + (32 * Scale)), true);
            Pill(project, Glyph.Repository, Muted, 157);
            Pill(role, Glyph.Agent, Color(0x8963cf), 102);
            Pill(action, symbol, tint, 142);
            draw.PopClipRect();
        }

        using var font = ImGuiRaii.Font(_bold, 13 * Scale);
        var left = at.X + (13 * Scale);
        var y = at.Y + (38 * Scale);
        if (unread)
        {
            draw.AddCircleFilled(new Vector2(left + (3 * Scale), y + (7 * Scale)), 3 * Scale, Pack(Accent));
            left += 13 * Scale;
        }

        var titleSize = Gui.CalcTextSize(title).X;
        draw.PushClipRect(at, new Vector2(right, at.Y + size.Y), true);
        draw.AddText(new Vector2(left, y), Gui.GetColorU32(ImGuiCol.Text), title);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            using var small = ImGuiRaii.Font(Gui.GetFont(), 11.5f * Scale);
            var label = new Vector2(left + titleSize + (8 * Scale), y - (2 * Scale));
            var width = Gui.CalcTextSize(detail).X + (12 * Scale);
            draw.AddRectFilled(label, label + new Vector2(width, 18 * Scale), Pack(Vector4.Lerp(Rail, Muted, 0.11f)), 4 * Scale);
            draw.AddText(label + (new Vector2(6, 3) * Scale), Pack(Muted), detail);
        }

        draw.PopClipRect();
        if (Gui.IsItemHovered())
        {
            Gui.SetTooltip($"{project}   ·   {role}   ·   {action}\n{title}   {detail}");
        }

        return hit;

        void Pill(string label, Glyph glyph, Vector4 ink, float max)
        {
            var point = new Vector2(x, at.Y + (8 * Scale));
            var width = Math.Min(max * Scale, Gui.CalcTextSize(label).X + (29 * Scale));
            var end = point + new Vector2(width, 21 * Scale);
            draw.AddRectFilled(point, end, Pack(Vector4.Lerp(Panel, ink, 0.10f)), 5 * Scale);
            draw.PushClipRect(point, end, true);
            Icon(glyph, point + (new Vector2(5, 4) * Scale), ink, 13);
            draw.AddText(point + (new Vector2(22, 4) * Scale), Pack(ink), label);
            draw.PopClipRect();
            x += width + (5 * Scale);
        }
    }
}