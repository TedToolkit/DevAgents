// -----------------------------------------------------------------------
// <copyright file="Widgets.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Numerics;

using Hexa.NET.ImGui;

using ktsu.ImGui.Markdown;
using ktsu.ImGui.SyntaxHighlighting;

using TedToolkit.Hexa.Raii;

namespace DevAgents.ImGui.Controls;

public sealed partial class Widgets
{
    private readonly Dictionary<string, MarkdownBlock> _blocks = [];

    private ImFontPtr _bold;

    private MarkdownConfig _markdown = new();

    public float Scale { get; private set; }

    public Vector4 Accent { get; private set; }

    public Vector4 Panel { get; private set; }

    public Vector4 Muted { get; private set; }

    public static Vector4 Color(int rgb)
    {
        return new((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);
    }

    public unsafe void Initialize(float scale, ImTextureRef icons)
    {
        Scale = scale;
        var io = Gui.GetIO();
        var fonts = Path.Combine(AppContext.BaseDirectory, "Fonts");
        _icons = icons;
        var config = Gui.ImFontConfig();
        ImFontPtr regular;
        ImFontPtr mono;
        try
        {
            config.OversampleH = 3;
            config.OversampleV = 2;
            config.PixelSnapH = false;
            regular = io.Fonts.AddFontFromFileTTF(Path.Combine(fonts, "IBMPlexSansSC-Regular.ttf"), 15 * scale, config);
            _bold = io.Fonts.AddFontFromFileTTF(Path.Combine(fonts, "IBMPlexSansSC-Bold.ttf"), 15 * scale, config);
            mono = io.Fonts.AddFontFromFileTTF(Path.Combine(fonts, "MapleMonoNormalNL-CN-Regular.ttf"), 14 * scale, config);
        }
        finally
        {
            config.Destroy();
        }

        io.FontDefault = regular;
        var style = Gui.GetStyle();
        style.DisabledAlpha = 0.55f;
        style.AntiAliasedFill = true;
        style.AntiAliasedLines = true;
        style.AntiAliasedLinesUseTex = false;
        style.WindowBorderSize = 0;
        style.ChildRounding = 9 * scale;
        style.WindowPadding = new Vector2(14, 12) * scale;
        style.FramePadding = new Vector2(9, 6) * scale;
        style.FrameRounding = 7 * scale;
        style.FrameBorderSize = 0;
        style.ScrollbarRounding = 6 * scale;
        style.PopupRounding = 8 * scale;
        style.ScrollbarSize = 5 * scale;
        style.ItemSpacing = new Vector2(7, 8) * scale;
        style.CellPadding = new Vector2(8, 6) * scale;
        _markdown = new()
        {
            FontResolver = (role, _) => role is MarkdownFontRole.Bold or MarkdownFontRole.BoldItalic
                or MarkdownFontRole.H1 or MarkdownFontRole.H2 or MarkdownFontRole.H3 ? _bold : regular,
            HeadingScales = [1.5f, 1.35f, 1.23f, 1.1f, 1, 1,],
            ParagraphSpacingPixels = 7 * scale,
            CodeBlockRenderer = (language, code) =>
            {
                using var font = ImGuiRaii.Font(mono, 14 * scale);
                ImGuiSyntaxHighlighting.Render(code.TrimEnd('\n'), language ?? "text");
            },
            OnLinkClicked = url => Gui.SetClipboardText(url),
        };
    }

    public void Theme(bool dark, int accent)
    {
        var style = Gui.GetStyle();
        var canvas = Color(dark ? 0x10151d : 0xf4f6fa);
        Canvas = canvas;
        Rail = Color(dark ? 0x141923 : 0xf8fafd);
        Panel = Color(dark ? 0x191f29 : 0xffffff);
        Muted = Color(dark ? 0x9baabd : 0x596a81);
        Accent = Color(accent);
        var soft = Vector4.Lerp(Panel, Accent, dark ? 0.24f : 0.12f);
        var hover = Vector4.Lerp(Panel, Accent, dark ? 0.40f : 0.22f);
        var border = Color(dark ? 0x303947 : 0xdde3ec);
        style.Colors[(int)ImGuiCol.WindowBg] = canvas;
        style.Colors[(int)ImGuiCol.ChildBg] = Panel;
        style.Colors[(int)ImGuiCol.PopupBg] = Panel;
        style.Colors[(int)ImGuiCol.FrameBg] = canvas;
        style.Colors[(int)ImGuiCol.Text] = Color(dark ? 0xe1e8f3 : 0x19273c);
        style.Colors[(int)ImGuiCol.TextDisabled] = Muted;
        style.Colors[(int)ImGuiCol.Separator] = border;
        style.Colors[(int)ImGuiCol.Border] = border;
        style.Colors[(int)ImGuiCol.TableBorderStrong] = border;
        style.Colors[(int)ImGuiCol.TableBorderLight] = border;
        style.Colors[(int)ImGuiCol.ScrollbarBg] = Vector4.Zero;
        style.Colors[(int)ImGuiCol.ScrollbarGrab] = border;
        style.Colors[(int)ImGuiCol.Button] = soft;
        style.Colors[(int)ImGuiCol.Header] = soft;
        style.Colors[(int)ImGuiCol.TableHeaderBg] = soft;
        style.Colors[(int)ImGuiCol.HeaderHovered] = hover;
        style.Colors[(int)ImGuiCol.ButtonHovered] = hover;
        style.Colors[(int)ImGuiCol.FrameBgHovered] = soft;
        style.Colors[(int)ImGuiCol.FrameBgActive] = soft;
        style.Colors[(int)ImGuiCol.HeaderActive] = hover;
        style.Colors[(int)ImGuiCol.ScrollbarGrabHovered] = Muted;
        style.Colors[(int)ImGuiCol.TextSelectedBg] = Accent with { W = 0.25f };
        style.Colors[(int)ImGuiCol.ButtonActive] = hover;
        style.Colors[(int)ImGuiCol.CheckMark] = Accent;
    }

    public void Heading(string title, float size = 19)
    {
        using var font = ImGuiRaii.Font(_bold, size * Scale);
        Wrap(title);
    }

    public void Hint(string? text)
    {
        using var color = ImGuiRaii.StyleColor(ImGuiCol.Text, Muted);
        Wrap(text);
    }

    public void Wrap(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        using var wrap = ImGuiRaii.TextWrapPos(Gui.GetCursorPosX() + Math.Max(Scale, Gui.GetContentRegionAvail().X));
        Gui.TextUnformatted(text);
    }

    public bool Action(string label, bool enabled = true, bool active = false)
    {
        using var disabled = ImGuiRaii.Disabled(!enabled);
        using var bg = ImGuiRaii.StyleColor(ImGuiCol.Button, active ? Accent : Gui.GetStyle().Colors[(int)ImGuiCol.Button]);
        using var fg = ImGuiRaii.StyleColor(ImGuiCol.Text, active ? Vector4.One : Gui.GetStyle().Colors[(int)ImGuiCol.Text]);
        return Gui.Button(label);
    }

    public bool Choice<T>(string label, T current, IEnumerable<T> items, Action<T> changed)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(changed);
        var start = Gui.GetCursorScreenPos();
        var width = Gui.CalcItemWidth();
        using var border = ImGuiRaii.StyleVar(ImGuiStyleVar.FrameBorderSize, Scale);
        using var combo = ImGuiRaii.Combo(label, current.ToString()!, ImGuiComboFlags.NoArrowButton);
        if (!combo)
        {
            Icon(Glyph.Down, start + new Vector2(width - (20 * Scale), (Gui.GetFrameHeight() / 2) - (6 * Scale)), Muted, 12);
        }

        if (!combo)
        {
            return false;
        }

        foreach (var item in items)
        {
            if (Gui.Selectable(item.ToString()!, item.Equals(current), ImGuiSelectableFlags.None, new Vector2(0, 22 * Scale)))
            {
                changed(item);
                return true;
            }
        }

        return false;
    }

    public void Markdown(string key, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        using var id = ImGuiRaii.ID(key);
        if (!_blocks.TryGetValue(key, out var block))
        {
            if (_blocks.Count >= 512)
            {
                _blocks.Remove(_blocks.Keys.First());
            }

            block = new();
            _blocks.Add(key, block);
        }

        var width = Gui.GetContentRegionAvail().X;
        if (block.CanSkip(text, width))
        {
            Gui.Dummy(new(width, block.Height));
            return;
        }

        var top = Gui.GetCursorPosY();
        block.Document(text, width).Render(_markdown);
        block.Height = Math.Max(0, Gui.GetCursorPosY() - top - Gui.GetStyle().ItemSpacing.Y);
    }
}