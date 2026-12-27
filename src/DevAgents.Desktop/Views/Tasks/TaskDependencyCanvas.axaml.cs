// -----------------------------------------------------------------------
// <copyright file="TaskDependencyCanvas.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDependencyCanvas : UserControl
{
    private IPointer? _pointer;

    private Point _origin;

    private Point _startOffset;

    private Point _offset;

    private double _zoom = 1;

    public TaskDependencyCanvas()
    {
        InitializeComponent();
    }

    private void CanvasPressed(object? sender, PointerPressedEventArgs args)
    {
        var properties = args.GetCurrentPoint(TaskGraphViewport).Properties;
        var isNode = args.Source is Control control && (control is Button || control.FindAncestorOfType<Button>() is not null);
        if (!(properties.IsRightButtonPressed || properties.IsMiddleButtonPressed || (properties.IsLeftButtonPressed && !isNode)))
        {
            return;
        }

        _pointer = args.Pointer;
        _origin = args.GetPosition(TaskGraphViewport);
        _startOffset = _offset;
        args.Pointer.Capture(TaskGraphViewport);
        args.Handled = true;
    }

    private void CanvasMoved(object? sender, PointerEventArgs args)
    {
        if (_pointer != args.Pointer)
        {
            return;
        }

        _offset = _startOffset + (args.GetPosition(TaskGraphViewport) - _origin);
        ApplyTransform();
        args.Handled = true;
    }

    private void CanvasReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (_pointer != args.Pointer)
        {
            return;
        }

        _pointer = null;
        args.Pointer.Capture(null);
        args.Handled = true;
    }

    private void CanvasCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        _pointer = null;
    }

    private void CanvasWheelChanged(object? sender, PointerWheelEventArgs args)
    {
        ZoomAt(args.GetPosition(TaskGraphViewport), Math.Pow(1.15, args.Delta.Y));
        args.Handled = true;
    }

    private void ZoomOut(object? sender, RoutedEventArgs args)
    {
        ZoomAt(new Rect(TaskGraphViewport.Bounds.Size).Center, 1 / 1.15);
    }

    private void ZoomIn(object? sender, RoutedEventArgs args)
    {
        ZoomAt(new Rect(TaskGraphViewport.Bounds.Size).Center, 1.15);
    }

    private void ZoomAt(in Point point, double factor)
    {
        var previous = _zoom;
        _zoom = Math.Clamp(previous * factor, 0.25, 3);
        var ratio = _zoom / previous;
        _offset = new(point.X - ((point.X - _offset.X) * ratio), point.Y - ((point.Y - _offset.Y) * ratio));
        ApplyTransform();
    }

    private void FitCanvas(object? sender, RoutedEventArgs args)
    {
        var bounds = TaskGraphViewport.Bounds;
        var width = TaskGraphContent.Width;
        var height = TaskGraphContent.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        _zoom = Math.Clamp(Math.Min(bounds.Width / width, bounds.Height / height), 0.25, 3);
        _offset = new((bounds.Width - (width * _zoom)) / 2, (bounds.Height - (height * _zoom)) / 2);
        ApplyTransform();
    }

    private void ResetCanvas(object? sender, RoutedEventArgs args)
    {
        _offset = default;
        _zoom = 1;
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        Canvas.SetLeft(TaskGraphContent, _offset.X);
        Canvas.SetTop(TaskGraphContent, _offset.Y);
        TaskGraphContent.RenderTransform = new ScaleTransform(_zoom, _zoom);
        TaskCanvasZoomButton.Content = _zoom.ToString("P0", CultureInfo.CurrentCulture);
    }
}