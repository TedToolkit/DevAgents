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
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

using MarkView.Avalonia.Rendering;

namespace DevAgents.Desktop.Views;

internal sealed class IssueAnnotationHighlightLayer : Canvas
{
    public static readonly StyledProperty<IReadOnlyList<IssueAnnotationCommentViewModel>> AnnotationsProperty =
        AvaloniaProperty.Register<IssueAnnotationHighlightLayer, IReadOnlyList<IssueAnnotationCommentViewModel>>(nameof(Annotations), []);

    private const double REFERENCE_HEIGHT = 13;

    private readonly Dictionary<TextBlock, IDisposable> _spacing = [];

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

        ResetSpacing();
        Refresh();
    }

    private void ResetSpacing()
    {
        foreach (var handle in _spacing.Values)
        {
            handle.Dispose();
        }

        _spacing.Clear();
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
                    .Where(rect => rect.Width > 0 && rect.Height > 0).Select(rect => new Highlight(annotation, rect, block.Control)));
            }

            if (highlights.Count == first)
            {
                continue;
            }

            // Use the end of the visible quote, including when it spans several lines.
            var anchor = highlights[^1];
            var placement = PlaceBadge(anchor.Bounds, annotation.Number, map, badges, clip);
            if (placement is { } bounds)
            {
                badges.Add(new(annotation, annotation.Number, bounds));
            }
            else if (anchor.Bounds.Top > clip.Top && anchor.Bounds.Bottom < clip.Bottom)
            {
                ReserveReferenceSpace(anchor.Block);
            }
        }

        Publish(highlights, badges);
    }

    private Rect? PlaceBadge(in Rect anchor, int number, TextMap map, List<Badge> badges, in Rect clip)
    {
        var width = 10 + (number.ToString(CultureInfo.CurrentCulture).Length * 6);
        var maxLeft = Math.Max(clip.Left, clip.Right - width);
        var right = Math.Clamp(Math.Ceiling(anchor.Right) + 1, clip.Left, maxLeft);
        var end = Math.Clamp(Math.Floor(anchor.Right - width), clip.Left, maxLeft);
        var above = Math.Floor(anchor.Top) - REFERENCE_HEIGHT - 1;
        var below = Math.Ceiling(anchor.Bottom) + 1;
        var positions = new Point[]
        {
            new(right, above + 4),
            new(end, above),
            new(right, above),
            new(right, anchor.Top),
            new(end, below),
            new(right, below),
            new(end - width - 1, above),
            new(end - width - 1, below),
        };
        foreach (var point in positions)
        {
            var candidate = new Rect(point, new Size(width, REFERENCE_HEIGHT));
            if (clip.Contains(candidate) && !candidate.Intersects(anchor)
                && !badges.Any(badge => badge.Bounds.Intersects(candidate))
                && !map.Blocks.Any(block => block.Overlaps(candidate.Deflate(0.5), this)))
            {
                return candidate;
            }
        }

        return null;
    }

    private void ReserveReferenceSpace(TextBlock block)
    {
        // A dense paragraph needs a gap between lines. Keep the Markdown, list bullets and selection offsets intact.
        const double GAP = REFERENCE_HEIGHT + 2;
        if (_spacing.ContainsKey(block) || block.LineSpacing >= GAP
            || block.SetValue(TextBlock.LineSpacingProperty, GAP, BindingPriority.Animation) is not { } handle)
        {
            return;
        }

        _spacing.Add(block, handle);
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

    private sealed record Highlight(IssueAnnotationCommentViewModel Annotation, Rect Bounds, TextBlock Block);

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
                // Avalonia includes the space following each line in its hit-test rectangle.
                var textHeight = rect.Height - Math.Max(0, Control.LineSpacing);
                yield return rect.WithHeight(textHeight).Translate(new Vector(origin.X, origin.Y));
            }
        }
    }
}