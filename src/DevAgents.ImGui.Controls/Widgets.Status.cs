// -----------------------------------------------------------------------
// <copyright file="Widgets.Status.cs" company="TedToolkit">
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
    public bool SummaryButton(string label, Glyph glyph, Vector4 color, int total,
        in ReadOnlySpan<(Glyph Icon, int Count, Vector4 Color)> highlights, bool hideZero = false)
    {
        using var font = ImGuiRaii.Font(_bold, 12 * Scale);
        var text = hideZero && total == 0 ? "" : total.ToString(System.Globalization.CultureInfo.CurrentCulture);
        var prefix = (19 * Scale) + Gui.CalcTextSize(text).X;
        var groupWidth = 0f;
        foreach (var item in highlights)
        {
            if (item.Count > 0)
            {
                groupWidth += (22 * Scale) + Gui.CalcTextSize(item.Count.ToString(System.Globalization.CultureInfo.CurrentCulture)).X;
            }
        }

        var start = Gui.GetCursorScreenPos();
        var width = prefix + groupWidth + ((groupWidth > 0 ? 27 : 14) * Scale);
        var hit = StatusButton(label, width);
        var draw = Gui.GetWindowDrawList();
        var at = start + (new Vector2(7, 7) * Scale);
        Icon(glyph, at, color, 15);
        var ink = Gui.GetColorU32(ImGuiCol.Text);
        draw.AddText(at + (new Vector2(19, 1) * Scale), ink, text);
        if (groupWidth == 0)
        {
            return hit;
        }

        at.X += prefix + (8 * Scale);
        var min = at - (new Vector2(1, 3) * Scale);
        var max = min + new Vector2(groupWidth + (7 * Scale), 21 * Scale);
        draw.AddRectFilled(min, max, Pack(Vector4.Lerp(Panel, Canvas, 0.6f)), 11 * Scale);
        draw.AddRect(min, max, Gui.GetColorU32(ImGuiCol.Border), 11 * Scale);
        at.X += 4 * Scale;
        foreach (var item in highlights)
        {
            if (item.Count <= 0)
            {
                continue;
            }

            var number = item.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
            Icon(item.Icon, at + new Vector2(0, Scale), item.Color, 13);
            draw.AddText(at + (new Vector2(16, 1) * Scale), Pack(Accent), number);
            at.X += (22 * Scale) + Gui.CalcTextSize(number).X;
        }

        return hit;
    }

    public bool StatusRow(string label, int count, Glyph? icon, Vector4 tint)
    {
        using var id = ImGuiRaii.ID(label);
        using var disabled = ImGuiRaii.Disabled(count == 0);
        using var flat = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        using var font = ImGuiRaii.Font(icon is null ? _bold : Gui.GetFont(), 13 * Scale);
        var width = Gui.GetContentRegionAvail().X;
        var height = icon is null ? 30 : 26;
        var at = Gui.GetCursorScreenPos();
        var hit = Gui.Button("##row", new Vector2(width, height * Scale));
        var draw = Gui.GetWindowDrawList();
        var ink = Gui.GetColorU32(icon is null ? ImGuiCol.Text : ImGuiCol.TextDisabled);
        var y = ((height - 13) / 2f) * Scale;
        if (icon is { } glyph)
        {
            Icon(glyph, at + (new Vector2(11, 6) * Scale), tint, 14);
        }

        var number = count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        draw.AddText(at + new Vector2((icon is null ? 12 : 35) * Scale, y), ink, label);
        draw.AddText(at + new Vector2(width - (14 * Scale) - Gui.CalcTextSize(number).X, y), ink, number);
        return hit;
    }

    public bool StatusButton(string label, float width)
    {
        using var id = ImGuiRaii.ID(label);
        using var flat = ImGuiRaii.StyleColor(ImGuiCol.Button, Vector4.Zero);
        var result = Gui.Button("##status", new Vector2(width, 29 * Scale));
        if (Gui.IsItemHovered())
        {
            Gui.SetTooltip(label);
        }

        return result;
    }

    public bool Ticker(string text, string reference, string age, Glyph action, Vector4 tint, float available)
    {
        using var font = ImGuiRaii.Font(_bold, 12 * Scale);
        var detail = !string.IsNullOrEmpty(age);
        var referenceWidth = detail ? Gui.CalcTextSize(reference).X + (24 * Scale) : 0;
        var prefix = detail ? referenceWidth + (53 * Scale) : 23 * Scale;
        var tail = detail ? Gui.CalcTextSize(age).X + (13 * Scale) : 0;
        var width = Math.Min(available, Gui.CalcTextSize(text).X + prefix + tail + (16 * Scale));
        if (width < 36 * Scale)
        {
            return false;
        }

        var start = Gui.GetCursorScreenPos() + new Vector2((available - width) / 2, 0);
        Gui.SetCursorScreenPos(start);
        var hit = StatusButton($"Agent activity  ·  {text}", width);
        var draw = Gui.GetWindowDrawList();
        var at = start + (new Vector2(7, 4) * Scale);
        draw.PushClipRect(start, start + new Vector2(width, 29 * Scale), true);
        if (detail && width > prefix + tail + (42 * Scale))
        {
            draw.AddRectFilled(at, at + new Vector2(referenceWidth, 20 * Scale), Pack(Rail), 5 * Scale);
            Icon(Glyph.Repository, at + (new Vector2(4) * Scale), Muted, 12);
            draw.AddText(at + (new Vector2(19, 4) * Scale), Gui.GetColorU32(ImGuiCol.Text), reference);
            at.X += referenceWidth + (4 * Scale);
            draw.AddCircleFilled(at + (new Vector2(10) * Scale), 10 * Scale, Pack(Rail));
            Icon(Glyph.Agent, at + (new Vector2(4) * Scale), Color(0x8060cb), 12);
            at.X += 24 * Scale;
            draw.AddRectFilled(at, at + (new Vector2(21, 20) * Scale), Pack(Vector4.Lerp(Canvas, tint, 0.12f)), 5 * Scale);
            Icon(action, at + (new Vector2(4) * Scale), tint, 12);
            at.X += 25 * Scale;
            draw.AddText(start + new Vector2(width - tail, 8 * Scale), Pack(Muted), age);
        }
        else
        {
            Icon(Glyph.Speaker, at + (new Vector2(0, 3) * Scale), Muted, 14);
            at.X += 20 * Scale;
            tail = 0;
        }

        draw.PushClipRect(start, start + new Vector2(width - tail - (4 * Scale), 29 * Scale), true);
        draw.AddText(at + new Vector2(0, 4 * Scale), Gui.GetColorU32(ImGuiCol.Text), text);
        draw.PopClipRect();
        draw.PopClipRect();
        return hit;
    }

    public void UsageRing(Vector2 center, Glyph symbol, double? first, double? second, bool split, bool connected, bool preferred)
    {
        var draw = Gui.GetWindowDrawList();
        var radius = 10 * Scale;
        if (first.HasValue || second.HasValue)
        {
            draw.AddCircle(center, radius, Gui.GetColorU32(ImGuiCol.Border), 32, 2 * Scale);
        }

        if (connected)
        {
            Arc(first, -MathF.PI / 2, split ? MathF.PI : MathF.Tau);
            if (split)
            {
                Arc(second, MathF.PI / 2, MathF.PI);
            }
        }

        var tint = symbol switch
        {
            Glyph.Sparkle => Color(0x3e74dc),
            Glyph.Burst => Color(0xd16646),
            _ => Color(0x0e967d),
        };
        Icon(symbol, center - (new Vector2(7) * Scale), tint, 14);
        if (!preferred)
        {
            return;
        }

        draw.AddLine(center + (new Vector2(-6, 15) * Scale), center + (new Vector2(6, 15) * Scale), Pack(Accent), 2 * Scale);

        void Arc(double? used, float from, float span)
        {
            if (used is not { } value || !double.IsFinite(value))
            {
                return;
            }

            var remaining = 1 - (float)Math.Clamp(value / 100, 0, 1);
            var color = remaining switch
            {
                < 0.1f => Color(0xdb4242),
                < 0.25f => Color(0xdd8b20),
                _ => Color(0x108666),
            };
            if (remaining <= 0)
            {
                draw.AddCircleFilled(center + (new Vector2(7, 7) * Scale), 3 * Scale, Pack(color));
                return;
            }

            draw.PathArcTo(center, radius, from, from + (remaining * span), 32);
            draw.PathStroke(Pack(color), ImDrawFlags.None, 2 * Scale);
        }
    }
}