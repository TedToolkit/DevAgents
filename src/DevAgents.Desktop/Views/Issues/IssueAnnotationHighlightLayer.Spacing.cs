// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationHighlightLayer.Spacing.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueAnnotationHighlightLayer
{
    private readonly Dictionary<Control, IDisposable> _margins = [];

    private readonly Dictionary<TextBlock, List<LineGap>> _gaps = [];

    private void ResetSpacing()
    {
        foreach (var handle in _margins.Values)
        {
            handle.Dispose();
        }

        _margins.Clear();
        foreach (var gaps in _gaps.Values)
        {
            // Restore split runs in reverse order, including multiple splits in the same original run.
            for (var i = gaps.Count - 1; i >= 0; i--)
            {
                gaps[i].Remove();
            }
        }

        _gaps.Clear();
    }

    private void ReserveReferenceSpace(Highlight anchor)
    {
        var block = anchor.Block;
        if (block.TranslatePoint(new Point(block.Padding.Left, block.Padding.Top), this) is not { } origin)
        {
            return;
        }

        if (anchor.Bounds.Top > origin.Y + 1)
        {
            ReserveLineGap(block, anchor.Bounds.Center.Y - origin.Y);
            return;
        }

        // Move a list item's marker and its text together when the first line needs room.
        Control target = block;
        if (block.Parent is StackPanel { Parent: Grid row, } panel && Grid.GetColumn(panel) > 0 && panel.Children[0] == block)
        {
            target = row;
        }

        var margin = target.Margin + new Thickness(0, REFERENCE_GAP, 0, 0);
        if (_margins.ContainsKey(target) || target.SetValue(MarginProperty, margin, BindingPriority.Animation) is not { } handle)
        {
            return;
        }

        _margins.Add(target, handle);
    }

    private void ReserveLineGap(TextBlock block, double y)
    {
        if (block.Inlines is not { } inlines)
        {
            return;
        }

        var top = 0d;
        foreach (var line in block.TextLayout.TextLines)
        {
            top += line.Height;
            if (top <= y)
            {
                continue;
            }

            var start = line.FirstTextSourceIndex;
            var end = start + line.Length;
            var gaps = _gaps.GetValueOrDefault(block) ?? [];
            if (gaps.Any(gap => gap.Offset >= start && gap.Offset < end))
            {
                return;
            }

            // MarkView indexes the original UTF-16 text. A layout-only object must occupy exactly
            // one existing position, otherwise every subsequent selection would shift by one.
            var text = inlines.Text ?? "";
            var limit = Math.Min(text.Length, end - Math.Max(line.NewLineLength, line.TrailingWhitespaceLength));
            var offset = GapPosition(text, start, limit);
            if (offset < 0)
            {
                return;
            }

            var width = block.TextLayout.HitTestTextRange(offset, 1).FirstOrDefault().Width;
            var character = text[offset];
            var box = new Border()
            {
                Width = width,
                Height = line.Height + REFERENCE_GAP,
                Padding = new(0, REFERENCE_GAP, 0, 0),
                UseLayoutRounding = false,
                IsHitTestVisible = false,
            };
            TextBlock.SetBaselineOffset(box, line.Baseline + REFERENCE_GAP);
            var spacer = new InlineUIContainer(box);
            if (InsertSpacer(inlines, offset, spacer) is not { } gap)
            {
                return;
            }

            gap.Offset = offset;
            gap.Character = character;
            gap.OriginalHeight = line.Height;
            gaps.Add(gap);
            _gaps[block] = gaps;
            return;
        }
    }

    private static int GapPosition(string text, int start, int limit)
    {
        if (limit <= start)
        {
            return -1;
        }

        var characters = StringInfo.ParseCombiningCharacters(text[start..limit]);
        var fallback = -1;
        var middle = start + ((limit - start) / 2);
        for (var i = characters.Length - 1; i >= 0; i--)
        {
            var offset = characters[i] + start;
            if ((i + 1 == characters.Length ? limit : characters[i + 1] + start) != offset + 1
                || text[offset] == '\uFFFC' || char.IsControl(text[offset]) || char.IsSurrogate(text[offset]))
            {
                continue;
            }

            if (text[offset] == ' ')
            {
                return offset;
            }

            // Keep the inline box away from a soft wrap. At the line edge it can change CJK break opportunities.
            if (fallback < 0 || Math.Abs(offset - middle) < Math.Abs(fallback - middle))
            {
                fallback = offset;
            }
        }

        return fallback;
    }

    private static LineGap? InsertSpacer(InlineCollection inlines, int offset, InlineUIContainer spacer)
    {
        for (var index = 0; index < inlines.Count; index++)
        {
            var inline = inlines[index];
            var length = inline switch
            {
                Run run => run.Text?.Length ?? 0,
                Span span => span.Inlines.Text?.Length ?? 0,
                LineBreak => Environment.NewLine.Length,
                _ => 1,
            };
            if (offset >= length)
            {
                offset -= length;
                continue;
            }

            if (inline is Span nested)
            {
                return InsertSpacer(nested.Inlines, offset, spacer);
            }

            if (inline is not Run { Text: { } text, } source)
            {
                return null;
            }

            if (text[offset] != ' ' && spacer.Child is Border box)
            {
                box.Child = new TextBlock()
                {
                    Text = text[offset].ToString(),
                    FontFamily = source.FontFamily,
                    FontSize = source.FontSize,
                    FontWeight = source.FontWeight,
                    FontStyle = source.FontStyle,
                    Foreground = source.Foreground,
                    UseLayoutRounding = false,
                };
            }

            var suffix = new Run(text[(offset + 1)..]);
            suffix.Classes.AddRange(source.Classes);
            source.Text = text[..offset];
            inlines.Insert(index + 1, spacer);
            inlines.Insert(index + 2, suffix);
            return new(inlines, spacer, source, suffix);
        }

        return null;
    }

    private sealed class LineGap(InlineCollection parent, InlineUIContainer spacer, Run source, Run suffix)
    {
        public int Offset { get; set; }

        public char Character { get; set; }

        public double OriginalHeight { get; set; }

        public void Remove()
        {
            _ = parent.Remove(spacer);
            source.Text += Character + suffix.Text;
            _ = parent.Remove(suffix);
        }
    }
}