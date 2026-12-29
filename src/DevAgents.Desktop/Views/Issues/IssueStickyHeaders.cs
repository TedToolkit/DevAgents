// -----------------------------------------------------------------------
// <copyright file="IssueStickyHeaders.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

/// <summary>Pin Issue titles while their details scroll out of view.</summary>
internal sealed class IssueStickyHeaders
{
    private const int MAX_HEADERS = 3;

    private readonly ScrollViewer _scroll;

    private readonly ItemsControl _list;

    private readonly ItemsControl _overlay;

    private readonly Dictionary<Uri, double> _compactHeights = [];

    private readonly ConditionalWeakTable<Control, StackPanel> _details = [];

    private readonly ConditionalWeakTable<Control, Button> _links = [];

    private bool _queued;

    public IssueStickyHeaders(ScrollViewer scroll, ItemsControl list, ItemsControl overlay)
    {
        _scroll = scroll;
        _list = list;
        _overlay = overlay;
        scroll.ScrollChanged += (_, _) => Invalidate();
        list.ContainerPrepared += (_, _) => Invalidate();
        list.ContainerClearing += (_, _) => Invalidate();
        overlay.SizeChanged += (_, _) => Invalidate();
        overlay.ContainerPrepared += (_, _) => Invalidate();
        list.SizeChanged += (_, args) =>
        {
            if (args.WidthChanged)
            {
                _compactHeights.Clear();
            }

            Invalidate();
        };
        list.PropertyChanged += (_, args) =>
        {
            if (args.Property != Control.TagProperty && args.Property != Visual.IsVisibleProperty)
            {
                return;
            }

            _compactHeights.Clear();
            Invalidate();
        };
    }

    public ObservableCollection<ObservedIssue> Rows { get; } = [];

    private void Invalidate()
    {
        if (_queued)
        {
            return;
        }

        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            Refresh();
        }, DispatcherPriority.Render);
    }

    private void Refresh()
    {
        if (_scroll.Offset.Y <= 0 || _list.Tag is not IReadOnlyDictionary<Uri, IssueBranch> { Count: > 0, } branches)
        {
            Clear();
            return;
        }

        var visible = MeasureVisibleRows(branches);
        if (visible.Count == 0)
        {
            Clear();
            return;
        }

        // A direct jump can leave the ancestors unrealized. Refine their estimated heights after the overlay lays out.
        var first = visible[0];

        // Walk from the closest parent up, reserving room for a child on small screens.
        var pinned = new List<Header>(MAX_HEADERS);
        var covered = 0d;
        var parent = first.Branch.HasChildren && first.Top < 0 ? first.Branch : first.Branch.Parent;
        while (parent is not null && pinned.Count < MAX_HEADERS)
        {
            var height = _compactHeights.GetValueOrDefault(parent.Item.Issue.Url, first.CompactHeight);
            if (pinned.Count > 0 && covered + height + first.Height > _scroll.Bounds.Height)
            {
                break;
            }

            pinned.Add(new(parent, height));
            covered += height;
            parent = parent.Parent;
        }

        pinned.Reverse();
        if (pinned.Count > 0 && pinned[^1].Branch == first.Branch)
        {
            covered -= pinned[^1].Height;
            pinned[^1] = first.Pin(covered);
            covered += pinned[^1].Height;
        }

        if (covered >= _scroll.Bounds.Height)
        {
            pinned.Clear();
            covered = 0;
        }

        // Pin a nested parent as it reaches the bottom of the pinned area, provided it fits there.
        foreach (var row in visible)
        {
            if (row.Top >= covered)
            {
                break;
            }

            if (row.Top < 0)
            {
                continue;
            }

            // A sibling crossing behind the shared parent replaces the outgoing header at that level.
            var branch = row.Branch;
            while (pinned.Count > 1 && branch.Depth <= pinned[^1].Branch.Depth && row.Top < covered - pinned[^1].Height)
            {
                covered -= pinned[^1].Height;
                pinned.RemoveAt(pinned.Count - 1);
            }

            if (pinned.Count < MAX_HEADERS && branch.HasChildren && branch.Parent == pinned.LastOrDefault().Branch
                && covered + row.CompactHeight + first.Height <= _scroll.Bounds.Height)
            {
                var header = row.Pin(covered);
                pinned.Add(header);
                covered += header.Height;
            }
        }

        if (!Rows.SequenceEqual(pinned.Select(header => header.Branch.Item), ReferenceEqualityComparer.Instance))
        {
            Clear();
            foreach (var header in pinned)
            {
                Rows.Add(header.Branch.Item);
            }
        }

        // The next group pushes the preceding header out of view, including when the rows wrap to different heights.
        var bottom = 0d;
        for (var index = 0; index < pinned.Count; index++)
        {
            var header = pinned[index];
            bottom += header.Height;
            if (_overlay.ContainerFromIndex(index) is not ContentPresenter container)
            {
                continue;
            }

            // Apply the scroll position before a newly pinned row draws its first frame.
            if (container.Child is null)
            {
                container.UpdateChild();
            }

            if (container.Child is not { } template)
            {
                continue;
            }

            var link = _links.GetValue(template, static host => host.GetVisualDescendants().OfType<Button>()
                .First(button => button.Name == "PinnedIssueLink"));
            link.Opacity = header.LinkOpacity;
            link.IsVisible = header.LinkOpacity > 0;
            var details = Details(template);
            details.MaxHeight = header.DetailsHeight;
            details.IsVisible = header.DetailsHeight > 0;
            if (details.IsVisible)
            {
                // Move full-size metadata behind the title. Only the clipping window shrinks.
                var metadata = details.Children[0];
                if (metadata.RenderTransform is not TranslateTransform translation)
                {
                    translation = new();
                    metadata.RenderTransform = translation;
                }

                translation.Y = header.DetailsOffset;
            }

            var shift = 0d;
            foreach (var row in visible)
            {
                if (row.Branch.RowIndex <= header.Branch.RowIndex || row.Branch.Depth > header.Branch.Depth || row.Top < 0)
                {
                    continue;
                }

                shift = Math.Min(0, row.Top - bottom);
                break;
            }

            container.ZIndex = pinned.Count - index;
            if (container.RenderTransform is TranslateTransform transform)
            {
                transform.Y = shift;
            }
            else if (shift < 0)
            {
                container.RenderTransform = new TranslateTransform(0, shift);
            }
        }
    }

    private List<VisibleRow> MeasureVisibleRows(IReadOnlyDictionary<Uri, IssueBranch> branches)
    {
        var visible = new List<VisibleRow>();
        foreach (var row in _list.GetRealizedContainers())
        {
            if (row is not ContentPresenter { Child: { } template, DataContext: ObservedIssue item, }
                || !branches.TryGetValue(item.Issue.Url, out var branch)
                || row.TranslatePoint(default, _scroll) is not { } origin || row.Bounds.Height <= 0)
            {
                continue;
            }

            if (origin.Y + row.Bounds.Height > 0 && origin.Y < _scroll.Bounds.Height)
            {
                var compactHeight = row.Bounds.Height - Details(template).Bounds.Height;
                if (branch.HasChildren)
                {
                    _compactHeights[item.Issue.Url] = compactHeight;
                }

                visible.Add(new(branch, origin.Y, row.Bounds.Height, compactHeight));
            }
        }

        visible.Sort(static (left, right) => left.Branch.RowIndex.CompareTo(right.Branch.RowIndex));
        foreach (var row in _overlay.GetRealizedContainers())
        {
            if (row is ContentPresenter { Child: { } template, DataContext: ObservedIssue item, } && row.Bounds.Height > 0)
            {
                var details = Details(template);
                _compactHeights[item.Issue.Url] = row.Bounds.Height - (details.IsVisible ? details.Bounds.Height : 0);
            }
        }

        return visible;
    }

    private StackPanel Details(Control template)
    {
        // A recycled presenter can replace its child. Cache only for the lifetime of that template.
        return _details.GetValue(template, static host => host.GetVisualDescendants().OfType<StackPanel>()
            .First(panel => panel.Name == "IssueDetails"));
    }

    private readonly record struct Header(IssueBranch Branch, double Height, double DetailsHeight = 0, double DetailsOffset = 0,
        double LinkOpacity = 1);

    private readonly record struct VisibleRow(IssueBranch Branch, double Top, double Height, double CompactHeight)
    {
        public Header Pin(double covered)
        {
            // Keep the bottom aligned with the next row until only the title remains.
            var full = Height - CompactHeight;
            var remaining = Math.Clamp(full + Top - covered, 0, full);
            var progress = full > 0 ? (full - remaining) / full : 1;
            return new(Branch, CompactHeight + remaining, remaining, remaining - full, progress);
        }
    }

    private void Clear()
    {
        if (Rows.Count == 0)
        {
            return;
        }

        Rows.Clear();
    }
}