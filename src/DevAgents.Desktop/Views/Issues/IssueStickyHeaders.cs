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
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

/// <summary>Keep full Issue rows pinned while their visible descendants scroll underneath.</summary>
internal sealed class IssueStickyHeaders
{
    private readonly ScrollViewer _scroll;

    private readonly ItemsControl _list;

    private readonly ItemsControl _overlay;

    private readonly Dictionary<Uri, double> _heights = [];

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

    private void Refresh()
    {
        if (_scroll.Offset.Y <= 0 || _list.Tag is not IReadOnlyDictionary<Uri, IssueBranch> { Count: > 0, } branches)
        {
            Clear();
            return;
        }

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

        if (visible.Count == 0)
        {
            Clear();
            return;
        }

        visible.Sort(static (left, right) => left.Top.CompareTo(right.Top));
        foreach (var row in _overlay.GetRealizedContainers())
        {
            if (row.DataContext is ObservedIssue item && row.Bounds.Height > 0)
            {
                _heights[item.Issue.Url] = row.Bounds.Height;
            }
        }

        // A direct jump can leave the ancestors unrealized. Refine their estimated heights after the overlay lays out.
        var first = visible[0].Branch;
        var estimate = _heights[first.Item.Issue.Url];
        double Height(IssueBranch branch)
        {
            return _heights.GetValueOrDefault(branch.Item.Issue.Url, estimate);
        }

        var pinned = new List<IssueBranch>();
        for (var parent = first.Parent; parent is not null; parent = parent.Parent)
        {
            pinned.Add(parent);
        }

        pinned.Reverse();
        if (first.HasChildren && visible[0].Top < 0)
        {
            pinned.Add(first);
        }

        var covered = pinned.Sum(Height);

        // Leave room to read at least one child, keeping the closest ancestors on small screens.
        while (pinned.Count > 1 && (pinned.Count > 3 || covered + estimate > _scroll.Bounds.Height))
        {
            covered -= Height(pinned[0]);
            pinned.RemoveAt(0);
        }

        if (covered >= _scroll.Bounds.Height)
        {
            pinned.Clear();
            covered = 0;
        }

        // Pin a nested parent as it reaches the bottom of the pinned area, provided it fits there.
        foreach (var (branch, top) in visible)
        {
            if (top >= covered || pinned.Count >= 3)
            {
                break;
            }

            if (top >= 0 && branch.HasChildren && branch.Parent == pinned.LastOrDefault()
                && covered + Height(branch) + estimate <= _scroll.Bounds.Height)
            {
                pinned.Add(branch);
                covered += Height(branch);
            }
        }

        if (!Rows.SequenceEqual(pinned.Select(branch => branch.Item), ReferenceEqualityComparer.Instance))
        {
            Clear();
            foreach (var branch in pinned)
            {
                Rows.Add(branch.Item);
            }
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
                if (branch == header || branch.Depth > header.Depth || top < 0)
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

    private void Clear()
    {
        if (Rows.Count == 0)
        {
            return;
        }

        Rows.Clear();
    }
}