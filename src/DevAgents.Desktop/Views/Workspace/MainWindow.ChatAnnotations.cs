// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatAnnotations.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private static readonly IBrush _regionColor = Brush.Parse("#C32D0A");

    private Point _regionStart;

    private IPointer? _regionPointer;

    private void ChatViewportResized(object? sender, SizeChangedEventArgs args)
    {
        ResetRegionDrag();
        LayoutChatRegions();
    }

    private void LayoutChatRegions()
    {
        var view = ChatImageViewport.Bounds.Size;
        ChatRegionLayer.Children.Clear();
        if (_previewedChatImage is not { } item || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        var size = item.OriginalSize;
        var scale = Math.Min(view.Width / size.Width, view.Height / size.Height);
        ChatImageSurface.Width = size.Width * scale;
        ChatImageSurface.Height = size.Height * scale;
        for (var index = 0; index < item.Annotations.Count; index++)
        {
            var note = item.Annotations[index];
            var box = note.Bounds;
            var selected = ReferenceEquals(note, ChatNoteText.DataContext);
            var frame = new Border()
            {
                BorderBrush = _regionColor,
                BorderThickness = new(selected ? 3 : 2),
                Background = selected ? Brush.Parse("#22F65323") : Brushes.Transparent,
                Cursor = ChatImageDetail.Cursor,
            };
            SetRegionBounds(frame, new(box.X * scale, box.Y * scale, box.Width * scale, box.Height * scale));
            frame.Tapped += (_, _) => EditChatNote(note);
            ChatRegionLayer.Children.Add(frame);
            var number = new Border()
            {
                Background = _regionColor,
                Padding = new(6, 2),
                CornerRadius = new(4),
                Child = new TextBlock() { Text = (index + 1).ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White, },
            };
            Canvas.SetLeft(number, Math.Max(0, Math.Min(box.X * scale, ChatImageSurface.Width - 32)));
            Canvas.SetTop(number, box.Y * scale >= 24 ? (box.Y * scale) - 24 : box.Y * scale);
            number.Tapped += (_, _) => EditChatNote(note);
            ChatRegionLayer.Children.Add(number);
        }
    }

    private static void SetRegionBounds(Control control, in Rect rect)
    {
        Canvas.SetLeft(control, rect.X);
        Canvas.SetTop(control, rect.Y);
        control.Width = rect.Width;
        control.Height = rect.Height;
    }

    private void BeginChatRegion(object? sender, RoutedEventArgs args)
    {
        ResetChatAnnotation();
        ChatDrawingLayer.IsVisible = true;
        DrawChatRegionButton.IsVisible = false;
        CancelChatRegionButton.IsVisible = true;
        ChatNotePanel.IsVisible = false;
        PreviewChatNotesButton.IsVisible = false;
        CancelChatRegionButton.Focus();
    }

    private void ChatRegionPressed(object? sender, PointerPressedEventArgs args)
    {
        if (_regionPointer is not null || !args.GetCurrentPoint(ChatDrawingLayer).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _regionStart = args.GetPosition(ChatDrawingLayer);
        _regionPointer = args.Pointer;
        args.Pointer.Capture(ChatDrawingLayer);
        args.Handled = true;
    }

    private Rect CurrentRegion(PointerEventArgs args)
    {
        var point = args.GetPosition(ChatDrawingLayer);
        var size = ChatDrawingLayer.Bounds.Size;
        var end = new Point(Math.Clamp(point.X, 0, size.Width), Math.Clamp(point.Y, 0, size.Height));
        return new Rect(_regionStart, end).Normalize();
    }

    private void ChatRegionMoved(object? sender, PointerEventArgs args)
    {
        if (!ReferenceEquals(_regionPointer, args.Pointer))
        {
            return;
        }

        SetRegionBounds(ChatRegionDraft, CurrentRegion(args));
        ChatRegionDraft.IsVisible = true;
        args.Handled = true;
    }

    private void ChatRegionReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (!ReferenceEquals(_regionPointer, args.Pointer) || _previewedChatImage is not { } item)
        {
            return;
        }

        var rect = CurrentRegion(args);
        var size = ChatDrawingLayer.Bounds.Size;
        ResetRegionDrag();
        args.Handled = true;
        if (rect.Width < 4 || rect.Height < 4)
        {
            return;
        }

        var note = new ChatImageAnnotation(ChatImageAnnotation.ToPixels(rect, size, item.OriginalSize));
        item.Annotations.Add(note);
        EditChatNote(note);
    }

    private void ChatRegionCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        _regionPointer = null;
        ChatRegionDraft.IsVisible = false;
    }

    private void ResetRegionDrag()
    {
        _regionPointer?.Capture(null);
        _regionPointer = null;
        ChatRegionDraft.IsVisible = false;
    }

    private void EditChatNote(ChatImageAnnotation note)
    {
        ResetChatAnnotation(note);
        ChatNoteText.Focus();
        ChatNoteText.CaretIndex = note.Text.Length;
    }

    private void RemoveChatNote(object? sender, RoutedEventArgs args)
    {
        if (ChatNoteText.DataContext is ChatImageAnnotation note)
        {
            _previewedChatImage?.Annotations.Remove(note);
        }

        FinishChatAnnotation(sender, args);
    }

    private void PreviewChatNotes(object? sender, RoutedEventArgs args)
    {
        var show = !ChatNotesPreview.IsVisible;
        ResetChatAnnotation();
        if (!show || DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        ChatNotesPreview.Text = ChatImagePacket.Create(model.Prompt, model.ChatImages)?.Text;
        ChatNotesPreview.IsVisible = true;
        ChatNotesPreview.Focus();
    }

    private void FinishChatAnnotation(object? sender, RoutedEventArgs args)
    {
        ResetChatAnnotation();
        DrawChatRegionButton.Focus();
    }

    private void ChatImageTapped(object? sender, TappedEventArgs args)
    {
        if (ChatNoteEditor.IsVisible || ChatNotesPreview.IsVisible)
        {
            FinishChatAnnotation(sender, args);
            return;
        }

        CloseChatImage();
    }

    private void ResetChatAnnotation(ChatImageAnnotation? selected = null)
    {
        if (DataContext is WorkspaceViewModel { IsDictating: true, } model)
        {
            model.StopDictationCommand.Execute(null);
        }

        ResetRegionDrag();
        ChatDrawingLayer.IsVisible = false;
        DrawChatRegionButton.IsVisible = true;
        CancelChatRegionButton.IsVisible = false;
        ChatNotesPreview.IsVisible = false;
        ChatNotesPreview.Text = "";
        ChatNoteText.DataContext = selected;
        DictateNoteButton.CommandParameter = selected;
        ChatNoteEditor.IsVisible = selected is not null;
        ChatNoteChoices.Children.Clear();
        ChatNotePanel.IsVisible = _previewedChatImage is { Annotations.Count: > 0, };
        PreviewChatNotesButton.IsVisible = ChatNotePanel.IsVisible;
        LayoutChatRegions();
        if (_previewedChatImage is not { } item)
        {
            return;
        }

        for (var index = 0; index < item.Annotations.Count; index++)
        {
            var note = item.Annotations[index];
            var button = new Button() { Content = $"#{index + 1}", Padding = new(12, 4), };
            button.Classes.Add(ReferenceEquals(selected, note) ? "primary" : "breadcrumb");
            button.Click += (_, _) => EditChatNote(note);
            ChatNoteChoices.Children.Add(button);
        }
    }
}