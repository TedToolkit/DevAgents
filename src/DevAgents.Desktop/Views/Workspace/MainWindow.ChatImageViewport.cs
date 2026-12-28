// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatImageViewport.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private double _chatZoom = 1;

    private Point _imageOrigin;

    private IPointer? _panPointer;

    private Vector _panAnchor;

    private void ResetImageView()
    {
        EndImagePan();
        _chatZoom = 1;
        _imageOrigin = default;
    }

    private void FitChatImage(object? sender, RoutedEventArgs args)
    {
        ResetImageView();
        LayoutChatRegions();
    }

    private void ChatViewportResized(object? sender, SizeChangedEventArgs args)
    {
        EndImagePan();
        ResetRegionDrag();
        if (_chatZoom > 1 && args.PreviousSize.Width > 0 && args.PreviousSize.Height > 0)
        {
            var ratio = Math.Min(args.NewSize.Width / ChatImageSurface.Width, args.NewSize.Height / ChatImageSurface.Height) * _chatZoom;
            _imageOrigin = new Rect(args.NewSize).Center - ((new Rect(args.PreviousSize).Center - _imageOrigin) * ratio);
        }

        LayoutChatRegions();
    }

    private void ZoomChatImage(object? sender, PointerWheelEventArgs args)
    {
        args.Handled = true;
        if (_regionPointer is not null || _panPointer is not null || _previewedChatImage is null)
        {
            return;
        }

        var zoom = Math.Clamp(Math.Round(_chatZoom * Math.Pow(1.2, args.Delta.Y), 8), 1, 32);
        if (zoom == _chatZoom)
        {
            return;
        }

        // Keep the same image pixel under the cursor until a viewport edge is reached.
        var anchor = args.GetPosition(ChatImageViewport);
        _imageOrigin = anchor - ((anchor - _imageOrigin) * (zoom / _chatZoom));
        _chatZoom = zoom;
        LayoutChatRegions();
    }

    private void PositionChatImage(in Point origin)
    {
        var view = ChatImageViewport.Bounds;
        _imageOrigin = new(ClampOrigin(origin.X, view.Width - ChatImageSurface.Width),
            ClampOrigin(origin.Y, view.Height - ChatImageSurface.Height));
        Canvas.SetLeft(ChatImageSurface, _imageOrigin.X);
        Canvas.SetTop(ChatImageSurface, _imageOrigin.Y);

        static double ClampOrigin(double position, double space)
        {
            return space >= 0 ? space / 2 : Math.Clamp(position, space, 0);
        }
    }

    private void RevealChatRegion(ChatImageAnnotation note)
    {
        if (_chatZoom <= 1)
        {
            return;
        }

        var view = new Rect(ChatImageViewport.Bounds.Size);
        var box = ChatRegionBounds(note);
        var center = box.Center + (Vector)_imageOrigin;
        if (view.Contains(center))
        {
            return;
        }

        PositionChatImage(new Point(view.Center.X - box.Center.X, view.Center.Y - box.Center.Y));
    }

    private void StartImagePan(object? sender, PointerPressedEventArgs args)
    {
        if (_regionPointer is not null || _panPointer is not null || _chatZoom <= 1
            || !args.GetCurrentPoint(ChatImageViewport).Properties.IsMiddleButtonPressed)
        {
            return;
        }

        _panAnchor = args.GetPosition(ChatImageViewport) - _imageOrigin;
        _panPointer = args.Pointer;
        args.Pointer.Capture(ChatImageViewport);
        ChatImageViewport.Cursor = new(StandardCursorType.SizeAll);
        args.Handled = true;
    }

    private void PanChatImage(object? sender, PointerEventArgs args)
    {
        if (args.Pointer != _panPointer)
        {
            return;
        }

        PositionChatImage(args.GetPosition(ChatImageViewport) - _panAnchor);
        args.Handled = true;
    }

    private void FinishImagePan(object? sender, PointerReleasedEventArgs args)
    {
        if (args.Pointer != _panPointer)
        {
            return;
        }

        PanChatImage(sender, args);
        EndImagePan();
    }

    private void ImagePanCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        if (args.Pointer != _panPointer)
        {
            return;
        }

        _panPointer = null;
        ChatImageViewport.Cursor = null;
    }

    private void EndImagePan()
    {
        _panPointer?.Capture(null);
        _panPointer = null;
        ChatImageViewport.Cursor = null;
    }
}