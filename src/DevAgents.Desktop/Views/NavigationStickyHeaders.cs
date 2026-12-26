// -----------------------------------------------------------------------
// <copyright file="NavigationStickyHeaders.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

/// <summary>Projects only the scrolled-off ancestors of the first visible navigation row.</summary>
internal sealed class NavigationStickyHeaders
{
    private const int HEADER_HEIGHT = 27;

    private readonly TreeView _tree;

    private ScrollViewer? _scroll;

    private ScrollContentPresenter? _viewport;

    private bool _queued;

    private (Vector Offset, Size Extent, Size Viewport)? _lastLayout;

    public NavigationStickyHeaders(TreeView tree)
    {
        _tree = tree;
        tree.LayoutUpdated += (_, _) => UpdateLayout();
        tree.ContainerPrepared += (_, _) => Invalidate();
        tree.ContainerClearing += (_, _) => Invalidate();
        tree.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => Invalidate());
    }

    public ObservableCollection<StickyNavigationHeader> Rows { get; } = [];

    public void Invalidate()
    {
        _lastLayout = null;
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

    public void Scroll(in Vector delta)
    {
        if (_scroll is not { } scroll)
        {
            return;
        }

        scroll.Offset = new(scroll.Offset.X, scroll.Offset.Y - (delta.Y * 48));
    }

    private void UpdateLayout()
    {
        if (_scroll?.IsAttachedToVisualTree() != true)
        {
            _scroll = null;
            _viewport = null;
        }

        _scroll ??= _tree.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (_scroll is not { } scroll || _lastLayout == (scroll.Offset, scroll.Extent, scroll.Viewport))
        {
            return;
        }

        Invalidate();
    }

    private void Refresh()
    {
        if (_scroll is not { } scroll || !_tree.IsEffectivelyVisible)
        {
            WorkspaceNavigationBuilder.Reconcile(Rows, []);
            return;
        }

        _lastLayout = (scroll.Offset, scroll.Extent, scroll.Viewport);
        if (scroll.Offset.Y <= 0)
        {
            WorkspaceNavigationBuilder.Reconcile(Rows, []);
            return;
        }

        _viewport ??= scroll.GetVisualDescendants().OfType<ScrollContentPresenter>().FirstOrDefault();
        if (_viewport is not { } viewport || FirstVisibleItem(_tree, viewport, Rows.Count * HEADER_HEIGHT) is not { } first)
        {
            WorkspaceNavigationBuilder.Reconcile(Rows, []);
            return;
        }

        var ancestors = new List<TreeViewItem>();
        for (TreeViewItem? item = first; item is not null; item = item.FindAncestorOfType<TreeViewItem>())
        {
            ancestors.Add(item);
        }

        ancestors.Reverse();
        var headers = new List<StickyNavigationHeader>();
        for (var depth = 0; depth < ancestors.Count; depth++)
        {
            var item = ancestors[depth];
            if (IsHiddenHeader(item, viewport, headers.Count * HEADER_HEIGHT))
            {
                headers.Add(new(item.DataContext!, depth));
            }
        }

        var limit = Math.Max(1, (int)(viewport.Bounds.Height / (HEADER_HEIGHT * 2)));
        WorkspaceNavigationBuilder.Reconcile(Rows, headers.TakeLast(limit).ToArray());
    }

    private static TreeViewItem? FirstVisibleItem(ItemsControl level, ScrollContentPresenter viewport, double overlayHeight)
    {
        var y = Math.Clamp(overlayHeight, 0, Math.Max(0, viewport.Bounds.Height - 1));
        TreeViewItem? first = null;
        var firstY = double.MaxValue;
        foreach (var item in level.GetRealizedContainers().OfType<TreeViewItem>())
        {
            if (!item.IsEffectivelyVisible || item.TranslatePoint(default, viewport) is not { } origin
                || origin.Y >= viewport.Bounds.Height || origin.Y + item.Bounds.Height <= y || origin.Y >= firstY)
            {
                continue;
            }

            first = item;
            firstY = origin.Y;
        }

        return first is { IsExpanded: true, } && firstY + HEADER_HEIGHT <= y
            ? FirstVisibleItem(first, viewport, overlayHeight) ?? first : first;
    }

    private static bool IsHiddenHeader(TreeViewItem item, ScrollContentPresenter viewport, double coveredHeight)
    {
        return item.IsExpanded && item.DataContext is WorkspaceRootNode or WorkspaceProjectGroup
            && item.TranslatePoint(default, viewport) is { } origin && origin.Y < coveredHeight;
    }
}