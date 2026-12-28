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
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private ChatImageAnnotation? _selectedChatNote;

    private ChatRegionEdit? _regionEdit;

    private Point _regionStart;

    private IPointer? _regionPointer;

    private void LayoutChatRegions()
    {
        var view = ChatImageViewport.Bounds.Size;
        ChatRegionLayer.Children.Clear();
        if (_previewedChatImage is not { } item || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        var size = item.OriginalSize;
        var scale = _chatZoom * Math.Min(view.Width / size.Width, view.Height / size.Height);
        ChatImageSurface.Width = size.Width * scale;
        ChatImageSurface.Height = size.Height * scale;
        PositionChatImage(_imageOrigin);
        ChatZoomLevel.Text = _chatZoom.ToString("P0", CultureInfo.CurrentCulture);

        // Draw smaller regions last so nested rectangles remain clickable.
        var badges = new List<Rect>();
        foreach (var note in item.Annotations.OrderByDescending(x => (long)x.Bounds.Width * x.Bounds.Height))
        {
            var rect = ChatRegionBounds(note);
            var frame = new Border() { DataContext = note, Child = new Border(), };
            frame.Classes.Add("chatRegion");
            SetRegionBounds(frame, rect);
            ChatRegionLayer.Children.Add(frame);

            var badge = AnnotationBadge.Create(note, note.Number);
            badge.Tapped += ChatRegionTapped;
            var placement = PlaceChatBadge(rect, note.Number, badges);
            badges.Add(placement);
            SetRegionBounds(badge, placement);
            ChatRegionLayer.Children.Add(badge);
        }

        HighlightChatRegions();
    }

    private Rect PlaceChatBadge(in Rect rect, int number, List<Rect> badges)
    {
        const double height = AnnotationBadge.HEIGHT;
        var width = AnnotationBadge.Width(number);
        var maxX = Math.Max(0, ChatImageSurface.Width - width);
        var maxY = Math.Max(0, ChatImageSurface.Height - height);
        var left = Math.Clamp(rect.Right - width, 0, maxX);
        var top = Math.Clamp(rect.Top >= height + 5 ? rect.Top - height - 5 : rect.Top + 5, 0, maxY);
        var placement = new Rect(left, top, width, height);
        foreach (var occupied in badges.OrderByDescending(badge => badge.Left))
        {
            if (placement.Intersects(occupied))
            {
                placement = placement.WithX(occupied.Left - width - 2);
            }
        }

        if (placement.Left >= 0)
        {
            return placement;
        }

        placement = placement.WithX(left);
        foreach (var occupied in badges.OrderBy(badge => badge.Left))
        {
            if (placement.Intersects(occupied))
            {
                placement = placement.WithX(Math.Min(occupied.Right + 2, maxX));
            }
        }

        return placement;
    }

    private void HighlightChatRegions()
    {
        foreach (var control in ChatRegionLayer.Children)
        {
            control.Classes.Set("selected", ReferenceEquals(control.DataContext, _selectedChatNote));
        }

        PositionChatHandles();
    }

    private void PositionChatHandles()
    {
        ChatResizeHandles.IsVisible = _selectedChatNote is not null;
        if (_selectedChatNote is not { } note)
        {
            return;
        }

        var box = ChatRegionBounds(note);

        // Keep a grabbable center even for very small selections.
        var width = Math.Max(28, box.Width);
        var height = Math.Max(28, box.Height);
        SetRegionBounds(ChatResizeHandles, new(box.Center.X - (width / 2) - 8, box.Center.Y - (height / 2) - 8,
            width + 16, height + 16));
    }

    private Rect ChatRegionBounds(ChatImageAnnotation note)
    {
        var size = _previewedChatImage!.OriginalSize;
        var sx = ChatImageSurface.Width / size.Width;
        var sy = ChatImageSurface.Height / size.Height;
        var box = note.Bounds;
        return new(box.X * sx, box.Y * sy, box.Width * sx, box.Height * sy);
    }

    private void ChatEditPressed(object? sender, PointerPressedEventArgs args)
    {
        if (_regionPointer is not null || ChatDrawingLayer.IsVisible || !ChatNotePanel.IsEnabled || args.Source is not Border target
            || !args.GetCurrentPoint(ChatImageSurface).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var start = args.GetPosition(ChatImageSurface);
        if (target.Classes.Contains("chatHandle") && _selectedChatNote is { } selected)
        {
            _regionEdit = new(selected, start, target.HorizontalAlignment, target.VerticalAlignment);
        }
        else if (target.Classes.Contains("chatRegion") && target.DataContext is ChatImageAnnotation note)
        {
            SelectChatNote(note);
            _regionEdit = new(note, start, HorizontalAlignment.Center, VerticalAlignment.Center);
        }
        else
        {
            return;
        }

        _regionPointer = args.Pointer;
        args.Pointer.Capture(ChatImageSurface);
        args.Handled = true;
    }

    private void ChatEditMoved(object? sender, PointerEventArgs args)
    {
        if (_regionEdit is not { } edit || !ReferenceEquals(args.Pointer, _regionPointer) || _previewedChatImage is not { } item)
        {
            return;
        }

        edit.Update(args.GetPosition(ChatImageSurface), ChatImageSurface.Bounds.Size, item.OriginalSize);
        args.Handled = true;
        if (!edit.HasMoved)
        {
            return;
        }

        var rect = ChatRegionBounds(edit.Note);
        foreach (var control in ChatRegionLayer.Children)
        {
            if (!ReferenceEquals(control.DataContext, edit.Note))
            {
                continue;
            }

            SetRegionBounds(control, control.Classes.Contains("chatRegion")
                ? rect : PlaceChatBadge(rect, edit.Note.Number, []));
        }

        PositionChatHandles();
    }

    private void ChatEditReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (_regionEdit is not { } edit || !ReferenceEquals(args.Pointer, _regionPointer) || _previewedChatImage is not { } item)
        {
            return;
        }

        edit.Update(args.GetPosition(ChatImageSurface), ChatImageSurface.Bounds.Size, item.OriginalSize);
        _regionEdit = null;
        ResetRegionDrag();
        args.Handled = true;
        if (edit.HasMoved)
        {
            LayoutChatRegions();
        }

        EditChatNote(edit.Note);
    }

    private void ChatEditCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        if (_regionEdit is null || !ReferenceEquals(_regionPointer, args.Pointer))
        {
            return;
        }

        _regionPointer = null;
        ResetRegionDrag();
        LayoutChatRegions();
    }

    private void ChatRegionTapped(object? sender, TappedEventArgs args)
    {
        if (sender is not Border { DataContext: ChatImageAnnotation note, } card || !AnnotationInteraction.IsCardTap(args.Source, card))
        {
            return;
        }

        args.Handled = true;
        RevealChatRegion(note);
        EditChatNote(note);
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
        ResetChatAnnotation();
        EditChatNote(note);
    }

    private void ChatRegionCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        _regionPointer = null;
        ChatRegionDraft.IsVisible = false;
    }

    private void ResetRegionDrag()
    {
        _regionEdit?.Cancel();
        _regionEdit = null;
        _regionPointer?.Capture(null);
        _regionPointer = null;
        ChatRegionDraft.IsVisible = false;
    }

    private void EditChatNote(ChatImageAnnotation note)
    {
        SelectChatNote(note);
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(_selectedChatNote, note))
            {
                return;
            }

            var editor = ChatNoteChoices.GetVisualDescendants().OfType<MarkdownEditableField>()
                .FirstOrDefault(box => ReferenceEquals(box.DataContext, note));
            editor?.FocusEditor();
            editor?.GetVisualAncestors().OfType<Border>().FirstOrDefault(border => border.Classes.Contains("chatNote"))?.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void SelectChatNote(ChatImageAnnotation? note)
    {
        if (!ReferenceEquals(_selectedChatNote, note))
        {
            if (_selectedChatNote is not null)
            {
                _selectedChatNote.IsSelected = false;
            }

            _selectedChatNote = note;
            if (note is not null)
            {
                note.IsSelected = true;
            }
        }

        HighlightChatRegions();
    }

    private void ChatNoteFocused(object? sender, RoutedEventArgs args)
    {
        if (sender is not MarkdownEditableField { DataContext: ChatImageAnnotation { IsSelected: false, } note, })
        {
            return;
        }

        RevealChatRegion(note);
        SelectChatNote(note);
    }

    private void LocateChatNote(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatImageAnnotation note, })
        {
            return;
        }

        RevealChatRegion(note);
        EditChatNote(note);
    }

    private void NavigateChatNote(object? sender, RoutedEventArgs args)
    {
        if (_previewedChatImage is not { Annotations.Count: > 0, } item)
        {
            return;
        }

        var notes = item.Annotations;
        var next = ReferenceEquals(sender, NextChatNoteButton);
        var start = next ? -1 : 0;
        var index = _selectedChatNote is null ? start : notes.IndexOf(_selectedChatNote);
        var note = notes[(index + (next ? 1 : -1) + notes.Count) % notes.Count];
        RevealChatRegion(note);
        EditChatNote(note);
    }

    private void RemoveChatNote(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatImageAnnotation note, } || _previewedChatImage is not { } item
            || !ReferenceEquals(note, _selectedChatNote) || !note.IsSelected || !ChatNotePanel.IsEnabled)
        {
            return;
        }

        item.Annotations.Remove(note);
        SelectChatNote(null);
        DrawChatRegionButton.Focus();
        UpdateChatNotePanel();
    }

    private void FinishChatAnnotation(object? sender, RoutedEventArgs args)
    {
        ResetChatAnnotation();
        DrawChatRegionButton.Focus();
    }

    private void ChatImageTapped(object? sender, TappedEventArgs args)
    {
        args.Handled = true;
        if (_chatZoom > 1 || _previewedChatImage is { Annotations.Count: > 0, })
        {
            FinishChatAnnotation(sender, args);
            return;
        }

        CloseChatImage();
    }

    private void ChatBackgroundTapped(object? sender, TappedEventArgs args)
    {
        if (_selectedChatNote is null || !AnnotationInteraction.IsBackground(args.Source, ChatImageSurface))
        {
            return;
        }

        FinishChatAnnotation(sender, args);
        args.Handled = true;
    }

    private void ResetChatAnnotation()
    {
        ResetRegionDrag();
        ChatDrawingLayer.IsVisible = false;
        DrawChatRegionButton.IsVisible = true;
        CancelChatRegionButton.IsVisible = false;
        SelectChatNote(null);
        UpdateChatNotePanel();
    }

    private void UpdateChatNotePanel()
    {
        var notes = _previewedChatImage?.Annotations;
        ChatNoteChoices.ItemsSource = notes;
        ChatNotePanel.IsVisible = notes is { Count: > 0, };
        if (notes is null)
        {
            ChatRegionLayer.Children.Clear();
            return;
        }

        ChatNoteCount.Text = notes.Count.ToString(CultureInfo.CurrentCulture);
        PreviousChatNoteButton.IsEnabled = notes.Count > 1;
        NextChatNoteButton.IsEnabled = notes.Count > 1;
        for (var i = 0; i < notes.Count; i++)
        {
            notes[i].Number = i + 1;
        }

        LayoutChatRegions();
    }
}