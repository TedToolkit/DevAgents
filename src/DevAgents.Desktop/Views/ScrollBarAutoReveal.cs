// -----------------------------------------------------------------------
// <copyright file="ScrollBarAutoReveal.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;

namespace DevAgents.Desktop.Views;

/// <summary>Reveals the native scroll bar during interaction without changing the content layout.</summary>
internal sealed class ScrollBarAutoReveal
{
    private readonly ScrollViewer _viewer;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1), };

    private ScrollBar? _bar;

    private ScrollBarAutoReveal(ScrollViewer viewer)
    {
        _viewer = viewer;
    }

    public static void Attach(ScrollViewer viewer)
    {
        new ScrollBarAutoReveal(viewer).Connect();
    }

    private void Connect()
    {
        _timer.Tick += (_, _) => Hide();
        _viewer.TemplateApplied += (_, args) =>
        {
            _bar = args.NameScope.Find<ScrollBar>("PART_VerticalScrollBar");
            Update(_viewer.IsPointerOver);
        };
        _viewer.PointerEntered += (_, _) => Reveal();
        _viewer.PointerExited += (_, _) => Hide();
        _viewer.ScrollChanged += (_, args) =>
        {
            if (args.OffsetDelta.Y == 0)
            {
                return;
            }

            Reveal();
        };
        _viewer.DetachedFromVisualTree += (_, _) => Hide();
    }

    private void Reveal()
    {
        Update(true);
        _timer.Stop();
        if (_viewer.IsPointerOver)
        {
            return;
        }

        _timer.Start();
    }

    private void Hide()
    {
        _timer.Stop();
        Update(false);
    }

    private void Update(bool visible)
    {
        if (_bar is not { Orientation: Orientation.Vertical, } bar)
        {
            return;
        }

        bar.Opacity = visible ? 1 : 0;
        bar.IsHitTestVisible = visible;
    }
}