// -----------------------------------------------------------------------
// <copyright file="MarkdownBlock.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using ktsu.ImGui.Markdown;

namespace DevAgents.ImGui.Controls;

internal sealed class MarkdownBlock
{
    private string? _source;

    private float _width;

    private MarkdownDocument? _parsed;

    public float Height { get; set; }

    public bool CanSkip(string text, float available)
    {
        return Height > 0 && _width == available && _source == text
            && !Hexa.NET.ImGui.ImGui.IsRectVisible(new System.Numerics.Vector2(available, Height));
    }

    public MarkdownDocument Document(string content, float available)
    {
        if (_parsed is null || _source != content || _width != available)
        {
            _width = available;
            _source = content;
            _parsed = new(WrapProse(content, available));
        }

        return _parsed;
    }

    /// <summary>ktsu 4.1.2 breaks on spaces. Insert display-only hard breaks for long CJK prose.</summary>
    private static string WrapProse(string value, float available)
    {
        var lines = value.Split('\n');
        var fenced = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                fenced = !fenced;
            }

            if (fenced || !line.Any(c => c >= '\u3000') || line.IndexOfAny(['|', '`', '*', '[', '#', '_', '>', '~',]) >= 0)
            {
                continue;
            }

            var pieces = new List<string>();
            var start = 0;
            var x = 0f;
            var elements = StringInfo.GetTextElementEnumerator(line);
            while (elements.MoveNext())
            {
                var part = elements.GetTextElement();
                var size = Hexa.NET.ImGui.ImGui.CalcTextSize(part, false).X;
                if (x + size > available - 24 && elements.ElementIndex > start)
                {
                    pieces.Add(line[start..elements.ElementIndex]);
                    start = elements.ElementIndex;
                    x = 0;
                }

                x += size;
            }

            pieces.Add(line[start..]);
            lines[i] = string.Join("  \n", pieces);
        }

        return string.Join('\n', lines);
    }
}