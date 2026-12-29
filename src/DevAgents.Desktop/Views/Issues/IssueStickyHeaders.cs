// -----------------------------------------------------------------------
// <copyright file="IssueStickyHeaders.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

/// <summary>Keep full Issue rows pinned while their visible descendants scroll underneath.</summary>
internal sealed class IssueStickyHeaders
{
    private const int MAX_HEADERS = 3;

    private readonly ScrollViewer _scroll;

    private readonly ItemsControl _list;

    private readonly ProjectRowList _overlay;

    private readonly Dictionary<Uri, double> _heights = [];

    private bool _queued;

    private bool _preparing;

    public IssueStickyHeaders(ScrollViewer scroll, ItemsControl list, ProjectRowList overlay)
    {
        _scroll = scroll;
        _list = list;
        _overlay = overlay;
        overlay.ReserveLimit = MAX_HEADERS;
        scroll.ScrollChanged += (_, _) => Invalidate();
        list.ContainerPrepared += (_, _) => Invalidate();
        list.ContainerClearing += (_, _) => Invalidate();
        overlay.SizeChanged += (_, _) => Invalidate();
        overlay.ContainerPrepared += (_, _) => Invalidate();
        list.SizeChanged += (_, args) =>
        {
            if (args.WidthChanged)
            {
                _heights.Clear();
            }

            Invalidate();
        };
        list.PropertyChanged += (_, args) =>
        {
            if (args.Property != Control.TagProperty && args.Property != Visual.IsVisibleProperty)
            {
                return;
            }

            _heights.Clear();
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

    private void QueueHeader()
    {
        if (_preparing || _overlay.ReservedCount >= MAX_HEADERS)
        {
            return;
        }

        _preparing = true;
        Dispatcher.UIThread.Post(PrepareNextHeader, DispatcherPriority.ApplicationIdle);
    }

    private void PrepareNextHeader()
    {
        _preparing = false;

        // Yield between templates. Scrolling before idle always takes the normal path.
        if (!_list.IsEffectivelyVisible || _scroll.Offset.Y > 0 || _scroll.Extent.Height <= _scroll.Viewport.Height
            || _list.Tag is not IReadOnlyDictionary<Uri, IssueBranch> branches
            || _list.ContainerFromIndex(_overlay.ReservedCount)?.DataContext is not ObservedIssue item
            || !branches.TryGetValue(item.Issue.Url, out var branch) || !branch.HasChildren
            || !_overlay.TryReserveRow(item, _list.Bounds.Width))
        {
            return;
        }

        QueueHeader();
    }

    private void Refresh()
    {
        if (_scroll.Offset.Y <= 0 || _list.Tag is not IReadOnlyDictionary<Uri, IssueBranch> { Count: > 0, } branches)
        {
            Clear();
            if (_scroll.Offset.Y <= 0)
            {
                QueueHeader();
            }

            return;
        }

        var visible = MeasureVisibleRows(branches);
        if (visible.Count == 0)
        {
            Clear();
            return;
        }

        // A direct jump can leave the ancestors unrealized. Refine their estimated heights after the overlay lays out.
        var first = visible[0].Branch;
        var estimate = _heights[first.Item.Issue.Url];
        double Height(IssueBranch branch)
        {
            return _heights.GetValueOrDefault(branch.Item.Issue.Url, estimate);
        }

        // Walk from the closest parent up, reserving room for a child on small screens.
        var pinned = new List<IssueBranch>(MAX_HEADERS);
        var covered = 0d;
        var parent = first.HasChildren && visible[0].Top < 0 ? first : first.Parent;
        while (parent is not null && pinned.Count < MAX_HEADERS)
        {
            var height = Height(parent);
            if (pinned.Count > 0 && covered + height + estimate > _scroll.Bounds.Height)
            {
                break;
            }

            pinned.Add(parent);
            covered += height;
            parent = parent.Parent;
        }

        pinned.Reverse();
        if (covered >= _scroll.Bounds.Height)
        {
            pinned.Clear();
            covered = 0;
        }

        // Pin a nested parent as it reaches the bottom of the pinned area, provided it fits there.
        foreach (var (branch, top) in visible)
        {
            if (top >= covered)
            {
                break;
            }

            if (top < 0)
            {
                continue;
            }

            // A sibling crossing behind the shared parent replaces the outgoing header at that level.
            while (pinned.Count > 1 && branch.Depth <= pinned[^1].Depth && top < covered - Height(pinned[^1]))
            {
                covered -= Height(pinned[^1]);
                pinned.RemoveAt(pinned.Count - 1);
            }

            if (pinned.Count < MAX_HEADERS && branch.HasChildren && branch.Parent == pinned.LastOrDefault()
                && covered + Height(branch) + estimate <= _scroll.Bounds.Height)
            {
                pinned.Add(branch);
                covered += Height(branch);
            }
        }

        // Preserve shared ancestors and their controls when only the last pinned levels change.
        var shared = 0;
        while (shared < Rows.Count && shared < pinned.Count && ReferenceEquals(Rows[shared], pinned[shared].Item))
        {
            shared++;
        }

        while (Rows.Count > shared)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        for (var i = shared; i < pinned.Count; i++)
        {
            Rows.Add(pinned[i].Item);
        }

        // The next group pushes the preceding header out of view, including when the rows wrap to different heights.
        var bottom = 0d;
        for (var index = 0; index < pinned.Count; index++)
        {
            var header = pinned[index];
            bottom += Height(header);
            if (_overlay.ContainerFromIndex(index) is not { } container)
            {
                continue;
            }

            var shift = 0d;
            foreach (var (branch, top) in visible)
            {
                if (branch.RowIndex <= header.RowIndex || branch.Depth > header.Depth || top < 0)
                {
                    continue;
                }

                shift = Math.Min(0, top - bottom);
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

    private List<(IssueBranch Branch, double Top)> MeasureVisibleRows(IReadOnlyDictionary<Uri, IssueBranch> branches)
    {
        var visible = new List<(IssueBranch Branch, double Top)>();
        foreach (var row in _list.GetRealizedContainers())
        {
            if (row.DataContext is not ObservedIssue item || !branches.TryGetValue(item.Issue.Url, out var branch)
                || row.TranslatePoint(default, _scroll) is not { } origin || row.Bounds.Height <= 0)
            {
                continue;
            }

            _heights[item.Issue.Url] = row.Bounds.Height;
            if (origin.Y + row.Bounds.Height > 0 && origin.Y < _scroll.Bounds.Height)
            {
                visible.Add((branch, origin.Y));
            }
        }

        visible.Sort(static (left, right) => left.Branch.RowIndex.CompareTo(right.Branch.RowIndex));
        foreach (var row in _overlay.GetRealizedContainers())
        {
            if (row.DataContext is ObservedIssue item && row.Bounds.Height > 0)
            {
                _heights[item.Issue.Url] = row.Bounds.Height;
            }
        }

        return visible;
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