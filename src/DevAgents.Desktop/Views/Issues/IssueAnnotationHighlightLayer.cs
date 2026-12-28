// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationHighlightLayer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

using MarkView.Avalonia.Rendering;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueAnnotationHighlightLayer : Canvas
{
    public static readonly StyledProperty<IReadOnlyList<IssueAnnotationCommentViewModel>> AnnotationsProperty =
        AvaloniaProperty.Register<IssueAnnotationHighlightLayer, IReadOnlyList<IssueAnnotationCommentViewModel>>(nameof(Annotations), []);

    private const double REFERENCE_HEIGHT = 13;

    private const double REFERENCE_GAP = REFERENCE_HEIGHT + 2;

    private MarkdownDocumentView? _document;

    private IReadOnlyList<Highlight> _highlights = [];

    private IReadOnlyList<Badge> _badges = [];

    public IReadOnlyList<IssueAnnotationCommentViewModel> Annotations
    {
        get
        {
            return GetValue(AnnotationsProperty);
        }

        set
        {
            SetValue(AnnotationsProperty, value);
        }
    }

    internal int HighlightCount
    {
        get
        {
            return _highlights.Select(marker => marker.Annotation.Id).Distinct().Count();
        }
    }

    internal void Attach(MarkdownDocumentView document)
    {
        _document = document;
        document.PropertyChanged += (_, change) =>
        {
            if (change.Property != MarkdownDocumentView.MarkdownProperty)
            {
                return;
            }

            _ = CancelResize();
            ResetSpacing();
        };
        document.LayoutUpdated += (_, _) => Refresh();
        document.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => Refresh(), RoutingStrategies.Bubble, true);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty && change.GetOldValue<Rect>().Width != Bounds.Width)
        {
            ResetSpacing();
        }

        if (change.Property != AnnotationsProperty)
        {
            return;
        }

        _ = CancelResize();
        if (Annotations.Count == 0 && _document is not null)
        {
            _document.Margin = default;
        }

        ResetSpacing();
        Refresh();
    }

    internal void UpdateSelection()
    {
        foreach (var control in Children)
        {
            var selected = control.DataContext is IssueAnnotationCommentViewModel { IsSelected: true, };
            control.Classes.Set("selected", selected);
            if (control.Classes.Contains("issueRegion"))
            {
                control.ZIndex = selected ? 1 : 0;
            }
        }

        UpdateHandles();
    }

    internal IssueAnnotationCommentViewModel? AnnotationAt(Point point)
    {
        return _highlights.LastOrDefault(marker => marker.Bounds.Contains(point))?.Annotation;
    }

    internal Rect? AnnotationBounds(Guid id)
    {
        return _highlights.FirstOrDefault(marker => marker.Annotation.Id == id)?.Bounds;
    }

    internal int? CaptureOffset(string quote, Point? start, Point? end)
    {
        var map = BuildMap();
        var matches = map.Matches(quote);
        if (matches.Count <= 1)
        {
            return matches.Count == 1 ? matches[0] : null;
        }

        if (start is not { } first || end is not { } last || map.OffsetAt(first, this) is not { } firstOffset
            || map.OffsetAt(last, this) is not { } lastOffset)
        {
            return null;
        }

        var selectionStart = Math.Min(firstOffset, lastOffset);
        return matches.MinBy(offset => Math.Abs(offset - selectionStart));
    }

    internal void Locate(IssueAnnotationCommentViewModel annotation)
    {
        var map = BuildMap();
        var range = Resolve(map, annotation);
        if (range is not { } location)
        {
            return;
        }

        map.Blocks.FirstOrDefault(block => block.Intersects(location.Start, location.Length))?.Control.BringIntoView();
        Refresh();
    }

    private void Refresh()
    {
        if (_document is null || Bounds.Width <= 0 || Bounds.Height <= 0 || Annotations.Count == 0)
        {
            Publish([], []);
            return;
        }

        var map = _resize?.Map ?? BuildMap();
        var viewport = _document.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault();

        // Only a scrollable document needs a strip for a reference clipped by the top edge.
        var scrolling = viewport is not null && viewport.Extent.Height > viewport.Viewport.Height;
        _document.Margin = new(0, scrolling ? REFERENCE_GAP : 0, 0, 0);
        var clip = viewport?.TranslatePoint(default, this) is { } origin && viewport is not null
            ? new Rect(origin, viewport.Bounds.Size).Intersect(new Rect(Bounds.Size)) : new Rect(Bounds.Size);
        var highlights = new List<Highlight>();
        var badges = new List<Badge>();
        var crowded = new List<Highlight>();
        foreach (var annotation in Annotations)
        {
            var range = _resize is { } edit && edit.Note == annotation ? edit.Range : Resolve(map, annotation);
            if (range is not { } location)
            {
                continue;
            }

            var first = highlights.Count;
            var index = 0;
            var lastVisible = -1;
            foreach (var block in map.Blocks.Where(block => block.Intersects(location.Start, location.Length)))
            {
                foreach (var rect in block.GetRects(location.Start, location.Length, this))
                {
                    var visible = rect.Intersect(clip);
                    if (visible.Width > 0 && visible.Height > 0)
                    {
                        lastVisible = index;
                        highlights.Add(new(annotation, visible, block.Control, index == 0, false));
                    }

                    index++;
                }
            }

            if (highlights.Count == first)
            {
                continue;
            }

            var anchor = highlights[first];

            // Inline formatting can split the first line into several hit-test rectangles.
            for (var i = first + 1; i < highlights.Count && highlights[i].Bounds.Top == anchor.Bounds.Top; i++)
            {
                if (highlights[i].Bounds.Right > anchor.Bounds.Right)
                {
                    anchor = highlights[i];
                }
            }

            highlights[^1] = highlights[^1] with { EndsRange = lastVisible == index - 1, };
            var bounds = PlaceBadge(anchor.Bounds, annotation.Number, badges, clip);
            if (_resize is null && ((!scrolling && anchor.Bounds.Top < REFERENCE_HEIGHT + 1)
                || map.Blocks.Any(block => block.Overlaps(bounds.Deflate(0.5), this))))
            {
                crowded.Add(anchor);
            }

            badges.Add(new(annotation, annotation.Number, bounds));
        }

        // Defer layout edits until all ranges have been measured against the same document.
        foreach (var marker in crowded.OrderByDescending(item => item.Bounds.Top))
        {
            ReserveReferenceSpace(marker);
        }

        Publish(highlights, badges);
    }

    private static Rect PlaceBadge(in Rect anchor, int number, List<Badge> badges, in Rect clip)
    {
        var width = 10 + (number.ToString(CultureInfo.CurrentCulture).Length * 6);
        var right = Math.Clamp(Math.Floor(anchor.Right), Math.Min(clip.Left + width, clip.Right), clip.Right);
        var above = Math.Max(0, Math.Floor(anchor.Top) - REFERENCE_HEIGHT - 1);
        var candidate = new Rect(right - width, above, width, REFERENCE_HEIGHT);
        foreach (var other in badges.OrderByDescending(item => item.Bounds.Left))
        {
            if (candidate.Intersects(other.Bounds))
            {
                candidate = candidate.WithX(other.Bounds.Left - width - 1);
            }
        }

        if (candidate.Left >= clip.Left)
        {
            return candidate;
        }

        candidate = candidate.WithX(clip.Left);
        foreach (var other in badges.OrderBy(item => item.Bounds.Right))
        {
            if (candidate.Intersects(other.Bounds))
            {
                candidate = candidate.WithX(other.Bounds.Right + 1);
            }
        }

        return candidate;
    }

    private void Publish(IReadOnlyList<Highlight> highlights, IReadOnlyList<Badge> badges)
    {
        if (_highlights.SequenceEqual(highlights) && _badges.SequenceEqual(badges))
        {
            return;
        }

        _highlights = highlights;
        _badges = badges;
        Children.Clear();
        foreach (var marker in highlights)
        {
            var frame = new Border()
            {
                DataContext = marker.Annotation,
                IsHitTestVisible = false,
                Child = new Border(),
                Width = marker.Bounds.Width,
                Height = marker.Bounds.Height,
            };
            frame.Classes.Add("issueRegion");
            SetLeft(frame, marker.Bounds.Left);
            SetTop(frame, marker.Bounds.Top);
            Children.Add(frame);
        }

        foreach (var placement in badges)
        {
            var badge = new Border()
            {
                DataContext = placement.Annotation,
                Width = placement.Bounds.Width,
                Height = placement.Bounds.Height,
                ZIndex = 2,
                Child = new TextBlock() { Text = $"[{placement.Number}]", IsHitTestVisible = false, },
            };
            badge.Classes.Add("issueReference");
            SetLeft(badge, placement.Bounds.Left);
            SetTop(badge, placement.Bounds.Top);
            Children.Add(badge);
        }

        UpdateSelection();
    }

    private static (int Start, int Length)? Resolve(TextMap map, IssueAnnotationCommentViewModel annotation)
    {
        var text = Normalize(annotation.Quote).Text;
        var matches = map.Matches(annotation.Quote);
        if (!annotation.IsEarlierRevision && annotation.TextOffset is { } offset && matches.Contains(offset))
        {
            annotation.LocationDiagnostic = "";
            return (offset, text.Length);
        }

        if (matches.Count == 1)
        {
            annotation.LocationDiagnostic = "";
            return (matches[0], text.Length);
        }

        annotation.LocationDiagnostic = matches.Count == 0 ? Localization.Issues.AnnotationTextNotFound
            : Localization.Issues.AnnotationMultipleMatches;
        return null;
    }

    private TextMap BuildMap()
    {
        var blocks = new List<TextBlockSpan>();
        var text = new StringBuilder();
        foreach (var block in _document?.GetVisualDescendants().OfType<MarkdownSelectableTextBlock>() ?? [])
        {
            var plainText = block.Inlines?.Text;
            var gaps = _gaps.GetValueOrDefault(block);
            if (gaps is not null && plainText is not null)
            {
                var chars = plainText.ToCharArray();
                foreach (var gap in gaps)
                {
                    chars[gap.Offset] = gap.Character;
                }

                plainText = new(chars);
            }

            var normalized = Normalize(string.IsNullOrEmpty(plainText) ? block.Text ?? "" : plainText);
            if (normalized.Text.Length == 0)
            {
                continue;
            }

            if (text.Length > 0)
            {
                _ = text.Append(' ');
            }

            blocks.Add(new(block, text.Length, normalized.Indices, gaps));
            _ = text.Append(normalized.Text);
        }

        return new(text.ToString(), blocks);
    }

    /// <summary>Maps whitespace-normalized text to rendered character positions across Markdown blocks.</summary>
    private static (string Text, IReadOnlyList<int> Indices) Normalize(string text)
    {
        var result = new StringBuilder(text.Length);
        var indices = new List<int>();
        var whitespace = -1;
        for (var index = 0; index < text.Length; index++)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                whitespace = index;
                continue;
            }

            if (whitespace >= 0 && result.Length > 0)
            {
                _ = result.Append(' ');
                indices.Add(whitespace);
            }

            whitespace = -1;
            _ = result.Append(text[index]);
            indices.Add(index);
        }

        return (result.ToString(), indices);
    }

    private sealed record Badge(IssueAnnotationCommentViewModel Annotation, int Number, Rect Bounds);

    private sealed record Highlight(IssueAnnotationCommentViewModel Annotation, Rect Bounds, TextBlock Block,
        bool StartsRange, bool EndsRange);

    private sealed record TextMap(string Text, IReadOnlyList<TextBlockSpan> Blocks)
    {
        public List<int> Matches(string quote)
        {
            var query = Normalize(quote).Text;
            var matches = new List<int>();
            if (query.Length == 0)
            {
                return matches;
            }

            for (var index = Text.IndexOf(query, StringComparison.Ordinal); index >= 0;
                index = Text.IndexOf(query, index + 1, StringComparison.Ordinal))
            {
                matches.Add(index);
            }

            return matches;
        }

        public int? OffsetAt(in Point point, Visual viewer, bool nearest = false)
        {
            int? offset = null;
            var distance = double.PositiveInfinity;
            foreach (var block in Blocks)
            {
                if (viewer.TranslatePoint(point, block.Control) is not { } local)
                {
                    continue;
                }

                var size = block.Control.Bounds.Size;
                var x = Math.Clamp(local.X, 0, size.Width);
                var y = Math.Clamp(local.Y, 0, size.Height);
                var gap = Math.Abs(local.Y - y) + Math.Abs(local.X - x);
                if ((!nearest && gap > 0) || gap >= distance)
                {
                    continue;
                }

                distance = gap;
                var padding = block.Control.Padding;
                var hit = block.Control.TextLayout.HitTestPoint(new Point(x - padding.Left, y - padding.Top)).CharacterHit;
                var position = hit.FirstCharacterIndex + hit.TrailingLength;
                offset = block.Start + block.Indices.TakeWhile(index => index < position).Count();
                if (distance == 0)
                {
                    break;
                }
            }

            return offset;
        }
    }

    private sealed record TextBlockSpan(TextBlock Control, int Start, IReadOnlyList<int> Indices, List<LineGap>? Gaps)
    {
        public bool Intersects(int start, int length)
        {
            return Start < start + length && start < Start + Indices.Count;
        }

        public bool Overlaps(Rect area, Visual viewer)
        {
            return Control.TranslatePoint(default, viewer) is { } origin && new Rect(origin, Control.Bounds.Size).Intersects(area)
                && GetRects(Start, Indices.Count, viewer).Any(rect => rect.Intersects(area));
        }

        public IEnumerable<Rect> GetRects(int start, int length, Visual viewer)
        {
            var first = Math.Max(start, Start) - Start;
            var last = Math.Min(start + length, Start + Indices.Count) - Start - 1;
            var padding = Control.Padding;
            if (Control.TranslatePoint(new Point(padding.Left, padding.Top), viewer) is not { } origin)
            {
                yield break;
            }

            var offset = Indices[first];
            foreach (var rect in Control.TextLayout.HitTestTextRange(offset, Indices[last] - offset + 1))
            {
                // Hit-testing includes the line ascent reserved for the reference. Highlight only the text below it.
                var height = TextHeight(rect);
                yield return new(origin.X + rect.Left, origin.Y + rect.Bottom - height, rect.Width, height);
            }
        }

        private double TextHeight(in Rect rect)
        {
            if (Gaps is not null)
            {
                var bottom = 0d;
                foreach (var line in Control.TextLayout.TextLines)
                {
                    bottom += line.Height;
                    if (rect.Center.Y >= bottom)
                    {
                        continue;
                    }

                    var start = line.FirstTextSourceIndex;
                    var gap = Gaps.Find(item => item.Offset >= start && item.Offset < start + line.Length);
                    return gap?.OriginalHeight ?? rect.Height;
                }
            }

            return rect.Height;
        }
    }
}