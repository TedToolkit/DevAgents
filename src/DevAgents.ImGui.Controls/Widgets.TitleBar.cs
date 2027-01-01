// -----------------------------------------------------------------------
// <copyright file="Widgets.TitleBar.cs" company="TedToolkit">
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
    public void WindowButtons(SdlWindowChrome chrome, DesktopWindow window)
    {
        ArgumentNullException.ThrowIfNull(chrome);
        ArgumentNullException.ThrowIfNull(window);
        if (!chrome.Integrated)
        {
            return;
        }

        using var flat = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameRounding, 0);
        using var normal = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        using var group = ImGuiRaii.StyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        Gui.SameLine(Gui.GetWindowWidth() - chrome.ControlsWidth);
        if (CaptionButton(Glyph.Minimize, "Minimize"))
        {
            chrome.Minimize();
        }

        Gui.SameLine();
        if (CaptionButton(chrome.Maximized ? Glyph.Restore : Glyph.Maximize, chrome.Maximized ? "Restore" : "Maximize"))
        {
            chrome.ToggleMaximized();
        }

        Gui.SameLine();
        using var danger = ImGuiRaii.StyleColor(ImGuiCol.ButtonHovered, Color(0xc42b1c));
        using var pressed = ImGuiRaii.StyleColor(ImGuiCol.ButtonActive, Color(0xa32317));
        if (!CaptionButton(Glyph.Close, "Close"))
        {
            return;
        }

        window.Close();
    }

    private bool CaptionButton(Glyph icon, string label)
    {
        using var id = ImGuiRaii.ID(label);
        Gui.SetCursorPosY(0);
        var start = Gui.GetCursorScreenPos();
        var size = new Vector2(SdlWindowChrome.BUTTON_WIDTH, SdlWindowChrome.HEIGHT) * Scale;
        var pressed = Gui.Button("##caption", size);
        var hover = Gui.IsItemHovered();
        var tint = icon == Glyph.Close && (hover || Gui.IsItemActive()) ? Vector4.One : Gui.GetStyle().Colors[(int)ImGuiCol.Text];
        Icon(icon, start + ((size - new Vector2(16 * Scale)) / 2), tint);
        if (hover)
        {
            Gui.SetTooltip(label);
        }

        return pressed;
    }
}