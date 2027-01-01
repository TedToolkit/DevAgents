// -----------------------------------------------------------------------
// <copyright file="Widgets.Fields.cs" company="TedToolkit">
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
    public void Search(string id, string hint, ref string text, float reserve, bool framed = false, string? shortcut = null)
    {
        var at = Gui.GetCursorScreenPos();
        using var scope = ImGuiRaii.ID(id);
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(framed ? 32 : 8, framed ? 16 : 7) * Scale);
        using var border = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameBorderSize, framed ? Scale : 0);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.FrameBg, Panel);
        Gui.SetNextItemWidth(-reserve * Scale);
        Gui.InputTextWithHint("##search", hint, ref text, 1024);
        if (framed)
        {
            Icon(Glyph.Search, at + (new Vector2(9, 15) * Scale), Muted, 15);
        }

        if (shortcut is null || text.Length != 0 || Gui.IsItemActive() || Gui.GetItemRectSize().X < 211 * Scale)
        {
            return;
        }

        using var font = ImGuiRaii.Font(Gui.GetFont(), 11 * Scale);
        var draw = Gui.GetWindowDrawList();
        var end = Gui.GetItemRectMax() - (new Vector2(7, 10) * Scale);
        var left = end - (new Vector2(40, 22) * Scale);
        draw.AddRectFilled(left, end, Pack(Rail), 4 * Scale);
        draw.AddRect(left, end, Gui.GetColorU32(ImGuiCol.Border), 4 * Scale);
        draw.AddText(left + (new Vector2(4, 5) * Scale), Pack(Muted), shortcut);
    }

    public bool TreeItem(string label, int depth, Glyph icon, bool selected, bool strong = false)
    {
        using var font = ImGuiRaii.Font(strong ? _bold : Gui.GetIO().FontDefault, 14 * Scale);
        var at = Gui.GetCursorScreenPos();
        var hit = Gui.Selectable("##row", selected, ImGuiSelectableFlags.None, new Vector2(0, 24 * Scale));
        var left = at + (new Vector2(depth < 0 ? 0 : 20 + (depth * 17), 5) * Scale);
        var tint = strong ? Color(0x12829a) : Accent;
        Icon(icon, left, icon == Glyph.Folder ? Color(0xd67114) : tint, 15);
        Gui.GetWindowDrawList().AddText(left + (new Vector2(21, 0) * Scale), Gui.GetColorU32(ImGuiCol.Text), label);
        return hit;
    }

    public bool Check(string label, ref bool value)
    {
        using var padding = ImGuiRaii.StyleVar(ImGuiStyleVar.FramePadding, new Vector2(2 * Scale));
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.FrameBg, value ? Accent : Vector4.Lerp(Canvas, Muted, 0.1f));
        using var mark = ImGuiRaii.StyleColor(ImGuiCol.CheckMark, value ? Vector4.One : Accent);
        using var hovered = ImGuiRaii.StyleColor(ImGuiCol.FrameBgHovered, value ? Accent : Vector4.Lerp(Canvas, Accent, 0.15f));
        return Gui.Checkbox(label, ref value);
    }

    public void Section(string heading, string? description = null)
    {
        Heading(heading, 17);
        using var small = ImGuiRaii.Font(Gui.GetFont(), 13 * Scale);
        Hint(description);
    }

    public void Setting(string title, string detail, Action control)
    {
        ArgumentNullException.ThrowIfNull(control);
        using var scope = ImGuiRaii.ID(title);
        using var pad = ImGuiRaii.StyleVar(ImGuiStyleVar.WindowPadding, new Vector2(15, 12) * Scale);
        using var rounding = ImGuiRaii.StyleVar(ImGuiStyleVar.ChildRounding, 8 * Scale);
        using var panel = ImGuiRaii.StyleColor(ImGuiCol.ChildBg, Panel);
        using var row = ImGuiRaii.Child("##setting", new Vector2(0, 73 * Scale), ImGuiChildFlags.Borders);
        if (!row)
        {
            return;
        }

        var width = Math.Min(210 * Scale, Gui.GetContentRegionAvail().X * 0.45f);
        using (var group = ImGuiRaii.Child("##description", new Vector2(-width - (10 * Scale), 0)))
        {
            if (group)
            {
                Wrap(title);
                using var small = ImGuiRaii.Font(Gui.GetFont(), 12 * Scale);
                Hint(detail);
            }
        }

        Gui.SameLine();
        Gui.SetCursorPosY(21 * Scale);
        Gui.SetNextItemWidth(width - (3 * Scale));
        using var border = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameBorderSize, Scale);
        control();
    }
}