// -----------------------------------------------------------------------
// <copyright file="Widgets.Rows.cs" company="TedToolkit">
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
    public bool ListRow(string id, string title, string project, string reference, Glyph icon,
        string detail, float trailing = 0, string? badge = null, Vector4? color = null)
    {
        using var scope = ImGuiRaii.ID(id);
        var start = Gui.GetCursorScreenPos();
        var width = Math.Max(1, Gui.GetContentRegionAvail().X - (trailing * Scale));
        var hit = Gui.Selectable("##open", false, ImGuiSelectableFlags.None, new Vector2(width, 58 * Scale));
        var draw = Gui.GetWindowDrawList();
        if (!Gui.IsItemVisible())
        {
            return hit;
        }

        var right = start.X + width;
        draw.PushClipRect(start, start + new Vector2(width, 58 * Scale), true);
        draw.AddText(start + (new Vector2(0, 6) * Scale), Gui.GetColorU32(ImGuiCol.Text), title);
        if (Gui.IsItemHovered() && Gui.CalcTextSize(title).X > width)
        {
            Gui.SetTooltip(title);
        }

        var at = start + (new Vector2(0, 37) * Scale);
        using var small = ImGuiRaii.Font(Gui.GetFont(), 13 * Scale);
        draw.AddText(at, Pack(Accent), project);
        at.X += Gui.CalcTextSize(project).X + (11 * Scale);
        draw.AddText(at, Gui.GetColorU32(ImGuiCol.Text), reference);
        at.X += Gui.CalcTextSize(reference).X + (13 * Scale);
        Icon(icon, at, Muted, 13);
        at.X += 19 * Scale;
        draw.AddText(at, Pack(Muted), detail);
        at.X += Gui.CalcTextSize(detail).X + (12 * Scale);
        if (badge is not null)
        {
            var length = Gui.CalcTextSize(badge).X + (15 * Scale);
            if (at.X + length < right)
            {
                draw.AddRectFilled(at - (new Vector2(0, 5) * Scale), at + new Vector2(length, 19 * Scale),
                    Pack(color ?? Accent), 9 * Scale);
                draw.AddText(at + (new Vector2(7, 0) * Scale), Pack(Vector4.One), badge);
            }
        }

        draw.PopClipRect();
        return hit;
    }

    public bool IssueRow(string title, string project, string reference, Glyph provider, string number,
        string? author, string assignees, string? milestone, string updated, string? type, string? typeColor,
        IEnumerable<(string Name, string Color)> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var start = Gui.GetCursorScreenPos();
        var width = Gui.GetContentRegionAvail().X;
        var size = new Vector2(width, 59 * Scale);
        var hit = Gui.Selectable("##issue", false, ImGuiSelectableFlags.None, size);
        if (!Gui.IsItemVisible())
        {
            return hit;
        }

        var draw = Gui.GetWindowDrawList();
        var hover = Gui.IsItemHovered();
        var mouse = Gui.GetMousePos();
        draw.PushClipRect(start, start + size + new Vector2(0, 6 * Scale), true);
        draw.AddText(start + new Vector2(0, 11 * Scale), Gui.GetColorU32(ImGuiCol.Text), title);
        if (hover && Gui.CalcTextSize(title).X > width)
        {
            Gui.SetTooltip(title);
        }

        var at = start + new Vector2(0, 43 * Scale);
        using var small = ImGuiRaii.Font(Gui.GetFont(), 13 * Scale);
        Text(project, Accent);
        Text(reference, Gui.GetStyle().Colors[(int)ImGuiCol.Text]);
        Symbol(provider, Accent, number);
        Text(number, Accent);
        if (author is not null)
        {
            Symbol(Glyph.Account, Muted, author);
            at.X += 10 * Scale;
        }

        if (!string.IsNullOrEmpty(assignees))
        {
            Symbol(Glyph.User, Muted, assignees);
            at.X += 10 * Scale;
        }

        if (!string.IsNullOrEmpty(milestone))
        {
            Symbol(Glyph.Flag, Muted, milestone);
            Text(milestone, Muted);
        }

        Symbol(Glyph.Clock, Muted, updated);
        Text(updated, Muted);
        if (!string.IsNullOrWhiteSpace(type))
        {
            var fallback = type.Equals("Bug", StringComparison.OrdinalIgnoreCase) ? 0xae1826 : 0x0758ab;
            Tag(type, typeColor, Color(fallback));
        }

        foreach (var (name, color) in labels)
        {
            Tag(name, color, Accent);
        }

        draw.PopClipRect();
        return hit;

        void Text(string text, Vector4 color)
        {
            draw.AddText(at, Pack(color), text);
            at.X += Gui.CalcTextSize(text).X + (10 * Scale);
        }

        void Symbol(Glyph icon, Vector4 tint, string tip)
        {
            Icon(icon, at - new Vector2(0, Scale), tint, 15);
            if (hover && mouse.X >= at.X && mouse.X <= at.X + (16 * Scale) && mouse.Y >= at.Y - (4 * Scale))
            {
                Gui.SetTooltip(tip);
            }

            at.X += 17 * Scale;
        }

        void Tag(string label, string? color, Vector4 fallback)
        {
            var length = Gui.CalcTextSize(label).X + (15 * Scale);
            if (at.X + length > start.X + width)
            {
                return;
            }

            var fill = int.TryParse(color?.TrimStart('#'), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var rgb)
                ? Vector4.Lerp(Color(rgb & 0xffffff), Color(0x101832), 0.26f) : fallback;
            draw.AddRectFilled(at - new Vector2(0, 6 * Scale), at + new Vector2(length, 20 * Scale), Pack(fill), 9 * Scale);
            draw.AddText(at + new Vector2(7 * Scale, 0), Pack(Vector4.One), label);
            at.X += length + (6 * Scale);
        }
    }

    public void RowMarker(Glyph glyph)
    {
        Icon(glyph, Gui.GetCursorScreenPos() + (new Vector2(12, 22) * Scale), Muted);
        Gui.Dummy(new Vector2(38, 55) * Scale);
        Gui.SameLine();
    }

    public bool RowAction(string label, bool enabled)
    {
        Gui.SameLine();
        Gui.SetCursorPosY(Gui.GetCursorPosY() + (13 * Scale));
        using var border = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameBorderSize, Scale);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.Button, Rail);
        using var disabled = ImGuiRaii.Disabled(!enabled);
        using var font = ImGuiRaii.Font(_bold, 14 * Scale);
        return Gui.Button(label, new Vector2(78, 34) * Scale);
    }
}