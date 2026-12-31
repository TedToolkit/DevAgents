// -----------------------------------------------------------------------
// <copyright file="Widgets.Icons.cs" company="TedToolkit">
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
    private static readonly Vector2 _atlasSize = new(837, 42 * Enum.GetValues<Glyph>().Length);

    private ImTextureRef _icons;

    public bool IconButton(Glyph icon, string label, bool enabled = true, Vector4? tint = null, bool primary = false)
    {
        using var disabled = ImGuiRaii.Disabled(!enabled);
        using var normal = ImGuiRaii.StyleColor(ImGuiCol.Button, primary ? tint ?? Accent : Vector4.Zero);
        using var hover = ImGuiRaii.StyleColor(ImGuiCol.ButtonHovered,
            primary ? Vector4.Lerp(tint ?? Accent, Color(0), 0.12f) : Gui.GetStyle().Colors[(int)ImGuiCol.ButtonHovered]);
        using var id = ImGuiRaii.ID(label);
        var start = Gui.GetCursorScreenPos();
        var hit = Gui.Button("##icon", new Vector2(28 * Scale));
        if (Gui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            Gui.SetTooltip(label);
        }

        Icon(icon, start + (new Vector2(5) * Scale), primary ? Vector4.One : tint ?? Accent, 18);
        return hit;
    }

    /// <summary>Use the exact pixel-size row from build/export-imgui-icons.ps1, including at fractional DPI.</summary>
    public void Icon(Glyph glyph, Vector2 at, Vector4 tint, float size = 16)
    {
        var pixels = MathF.Round(size * Scale);
        var cell = Math.Clamp(pixels, 10, 40);

        // Each preceding cell occupies its pixel width plus two transparent columns.
        var offset = new Vector2(1 + ((cell - 10) * (cell + 13) / 2), 1 + ((int)glyph * 42));
        var start = new Vector2(MathF.Round(at.X), MathF.Round(at.Y));
        Gui.GetWindowDrawList().AddImage(_icons, start, start + new Vector2(pixels), offset / _atlasSize,
            (offset + new Vector2(cell)) / _atlasSize, Gui.GetColorU32(tint));
    }
}