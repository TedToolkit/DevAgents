// -----------------------------------------------------------------------
// <copyright file="Widgets.Navigation.cs" company="TedToolkit">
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
    public Vector4 Canvas { get; private set; }

    public Vector4 Rail { get; private set; }

    public void Logo(ImTextureRef texture, float size)
    {
        var at = Gui.GetCursorScreenPos();
        var extent = new Vector2(size * Scale);
        Gui.Dummy(extent);
        Gui.GetWindowDrawList().AddImage(texture, at, at + extent);
    }

    public bool Tab(string label, bool selected, int? count)
    {
        using var font = ImGuiRaii.Font(_bold, 15 * Scale);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        using var fg = ImGuiRaii.StyleColor(ImGuiCol.Text, selected ? Accent : Gui.GetStyle().Colors[(int)ImGuiCol.Text]);
        var text = count?.ToString(System.Globalization.CultureInfo.CurrentCulture);
        var width = Gui.CalcTextSize(label).X + ((text is null ? 16 : 40) * Scale);
        var at = Gui.GetCursorScreenPos();
        using var id = ImGuiRaii.ID(label);
        var clicked = Gui.Button("##tab", new Vector2(width, 38 * Scale));
        var draw = Gui.GetWindowDrawList();
        draw.AddText(at + (new Vector2(8, 9) * Scale), Gui.GetColorU32(ImGuiCol.Text), label);
        if (text is not null)
        {
            var top = at + new Vector2(width - (28 * Scale), 6 * Scale);
            draw.AddRectFilled(top, top + (new Vector2(26, 22) * Scale), Pack(Vector4.Lerp(Canvas, Muted, 0.08f)), 11 * Scale);
            using var small = ImGuiRaii.Font(Gui.GetIO().FontDefault, 12 * Scale);
            draw.AddText(top + (((new Vector2(26, 22) * Scale) - Gui.CalcTextSize(text)) / 2), Gui.GetColorU32(ImGuiCol.Text), text);
        }

        if (selected)
        {
            draw.AddRectFilled(at + (new Vector2(18, 36) * Scale), Gui.GetItemRectMax() - new Vector2(16 * Scale, 0),
                Pack(Accent), 2 * Scale);
        }

        return clicked;
    }

    public void Badge(string text, Vector4 color)
    {
        using var font = ImGuiRaii.Font(_bold, 12 * Scale);
        var at = Gui.GetCursorScreenPos();
        var size = Gui.CalcTextSize(text, false) + (new Vector2(14, 9) * Scale);
        var draw = Gui.GetWindowDrawList();
        draw.AddRectFilled(at, at + size, Pack(color), 9 * Scale);
        draw.AddText(at + (new Vector2(7, 4) * Scale), Pack(Vector4.One), text);
        Gui.Dummy(size);
    }

    public bool Card(string title, string description, Glyph symbol, bool enabled, bool instant, bool local)
    {
        using var disabled = ImGuiRaii.Disabled(!enabled);
        var start = Gui.GetCursorScreenPos();
        var extent = new Vector2(Math.Max(1, Gui.GetContentRegionAvail().X), 72 * Scale);
        using var id = ImGuiRaii.ID(title);
        using var flat = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        var clicked = Gui.Button("##preset", extent);
        var draw = Gui.GetWindowDrawList();
        var hovered = Gui.IsItemHovered();
        var color = hovered ? Gui.GetStyle().Colors[(int)ImGuiCol.ButtonHovered] : Rail;
        draw.AddRectFilled(start, start + extent, Pack(color), 10 * Scale);
        draw.AddRect(start, start + extent, Pack(hovered ? Accent : Gui.GetStyle().Colors[(int)ImGuiCol.Border]), 10 * Scale);
        draw.AddRectFilled(start + (new Vector2(11, 21) * Scale), start + (new Vector2(42, 52) * Scale),
            Pack(Vector4.Lerp(Canvas, Muted, 0.08f)), 8 * Scale);
        var tint = local ? Color(0x108480) : Color(0x7353c6);
        Icon(symbol, start + (new Vector2(18, 28) * Scale), tint);
        using var font = ImGuiRaii.Font(_bold, 13 * Scale);
        draw.AddText(start + (new Vector2(52, 16) * Scale), Pack(Gui.GetStyle().Colors[(int)ImGuiCol.Text]), title);
        using var small = ImGuiRaii.Font(_bold, 12 * Scale);
        var max = extent.X - (93 * Scale);
        draw.PushClipRect(start, start + new Vector2(extent.X - (35 * Scale), extent.Y), true);
        draw.AddText(start + (new Vector2(52, 43) * Scale), Pack(Muted), description);
        draw.PopClipRect();
        Icon(instant ? Glyph.Bolt : Glyph.Chevron, start + new Vector2(extent.X - (29 * Scale), 29 * Scale),
            instant ? Color(0x108460) : Muted, 15);
        if (hovered && (instant || Gui.CalcTextSize(description).X > max))
        {
            var action = local ? "Run locally" : "Start an AI request";
            Gui.SetTooltip(instant ? action : description);
        }

        return clicked;
    }

    private static uint Pack(Vector4 color)
    {
        return Gui.ColorConvertFloat4ToU32(color);
    }
}