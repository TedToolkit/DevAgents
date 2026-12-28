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

internal sealed class IssueAnnotationHighlightLayer : Canvas
{
    public static readonly StyledProperty<IReadOnlyList<IssueAnnotationCommentViewModel>> AnnotationsProperty =
        AvaloniaProperty.Register<IssueAnnotationHighlightLayer, IReadOnlyList<IssueAnnotationCommentViewModel>>(nameof(Annotations), []);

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
        document.LayoutUpdated += (_, _) => Refresh();
        document.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => Refresh(), RoutingStrategies.Bubble, true);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != AnnotationsProperty)
        {
            return;
        }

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

        var map = BuildMap();
        var viewport = _document.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault();
        var clip = viewport?.TranslatePoint(default, this) is { } origin && viewport is not null
            ? new Rect(origin, viewport.Bounds.Size).Intersect(new Rect(Bounds.Size)) : new Rect(Bounds.Size);
        var highlights = new List<Highlight>();
        var badges = new List<Badge>();
        foreach (var annotation in Annotations)
        {
            if (Resolve(map, annotation) is not { } location)
            {
                continue;
            }

            var first = highlights.Count;
            foreach (var block in map.Blocks.Where(block => block.Intersects(location.Start, location.Length)))
            {
                highlights.AddRange(block.GetRects(location.Start, location.Length, this).Select(rect => rect.Intersect(clip))
                    .Where(rect => rect.Width > 0 && rect.Height > 0).Select(rect => new Highlight(annotation, rect)));
            }

            if (highlights.Count > first)
            {
                var placement = PlaceBadge(highlights[first].Bounds, annotation.Number, map, badges);
                badges.Add(new(annotation, annotation.Number, placement));
            }
        }

        Publish(highlights, badges);
    }

    private Rect PlaceBadge(in Rect anchor, int number, TextMap map, List<Badge> badges)
    {
        const double HEIGHT = 13;
        var width = 10 + (number.ToString(CultureInfo.CurrentCulture).Length * 6);
        var maxLeft = Math.Max(0, Bounds.Width - width);

        // Prefer a superscript after the quote, then try the space above either end.
        var right = Math.Min(anchor.Right + 1, maxLeft);
        var above = anchor.Top - HEIGHT;
        var candidates = new Rect[]
        {
            new(right, above + 4, width, HEIGHT),
            new(Math.Min(anchor.Right - width, maxLeft), above, width, HEIGHT),
            new(Math.Min(anchor.Left, maxLeft), above, width, HEIGHT),
            new(right, anchor.Top, width, HEIGHT),
        };
        foreach (var reference in candidates)
        {
            if (reference.Top >= 0 && reference.Left >= 0 && !reference.Intersects(anchor)
                && !badges.Any(badge => badge.Bounds.Intersects(reference))
                && !map.Blocks.Any(block => block.Overlaps(reference.Deflate(0.5), this)))
            {
                return reference;
            }
        }

        // Dense lines fall back to the margin so the reference never masks the quoted words.
        var maxTop = Math.Max(0, Bounds.Height - HEIGHT);
        var y = Math.Clamp(anchor.Top, 0, maxTop);
        var margin = new Rect(0, y, Math.Min(22, width), HEIGHT);
        for (var offset = 0d; offset <= Bounds.Height; offset += HEIGHT + 2)
        {
            foreach (var top in new[] { y + offset, y - offset, })
            {
                var candidate = margin.WithY(top);
                if (top >= 0 && top <= maxTop && !badges.Any(badge => badge.Bounds.Intersects(candidate)))
                {
                    return candidate;
                }
            }
        }

        return margin;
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
            var normalized = Normalize(string.IsNullOrEmpty(plainText) ? block.Text ?? "" : plainText);
            if (normalized.Text.Length == 0)
            {
                continue;
            }

            if (text.Length > 0)
            {
                _ = text.Append(' ');
            }

            blocks.Add(new(block, text.Length, normalized.Indices));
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

    private sealed record Highlight(IssueAnnotationCommentViewModel Annotation, Rect Bounds);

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

        public int? OffsetAt(in Point point, Visual viewer)
        {
            foreach (var block in Blocks)
            {
                if (viewer.TranslatePoint(point, block.Control) is not { } local || !new Rect(block.Control.Bounds.Size).Contains(local))
                {
                    continue;
                }

                var padding = block.Control.Padding;
                var position = block.Control.TextLayout.HitTestPoint(new Point(local.X - padding.Left, local.Y - padding.Top)).TextPosition;
                return block.Start + block.Indices.TakeWhile(index => index < position).Count();
            }

            return null;
        }
    }

    private sealed record TextBlockSpan(TextBlock Control, int Start, IReadOnlyList<int> Indices)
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
                yield return rect.Translate(new Vector(origin.X, origin.Y));
            }
        }
    }
}