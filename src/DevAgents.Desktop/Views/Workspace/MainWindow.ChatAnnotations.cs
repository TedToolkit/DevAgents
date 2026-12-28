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
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private ChatImageAnnotation? _selectedChatNote;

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
        ChatSelectedRegion.IsVisible = false;
        if (_previewedChatImage is not { } item || view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        var size = item.OriginalSize;
        var scale = Math.Min(view.Width / size.Width, view.Height / size.Height);
        ChatImageSurface.Width = size.Width * scale;
        ChatImageSurface.Height = size.Height * scale;
        if (_selectedChatNote is not { Bounds: var box, })
        {
            return;
        }

        SetRegionBounds(ChatSelectedRegion, new(box.X * scale, box.Y * scale, box.Width * scale, box.Height * scale));
        ChatSelectedRegion.IsVisible = true;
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

            var editor = ChatNoteChoices.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(box => ReferenceEquals(box.DataContext, note));
            editor?.BringIntoView();
            editor?.Focus();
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

            if (DataContext is WorkspaceViewModel { IsDictating: true, } model)
            {
                model.StopDictationCommand.Execute(null);
            }

            _selectedChatNote = note;
            if (note is not null)
            {
                note.IsSelected = true;
            }
        }

        LayoutChatRegions();
    }

    private void ChatNoteFocused(object? sender, RoutedEventArgs args)
    {
        if (sender is not TextBox { DataContext: ChatImageAnnotation note, })
        {
            return;
        }

        SelectChatNote(note);
    }

    private void LocateChatNote(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatImageAnnotation note, })
        {
            return;
        }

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
        EditChatNote(notes[(index + (next ? 1 : -1) + notes.Count) % notes.Count]);
    }

    private void RemoveChatNote(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatImageAnnotation note, } || _previewedChatImage is not { } item)
        {
            return;
        }

        item.Annotations.Remove(note);
        if (ReferenceEquals(note, _selectedChatNote))
        {
            SelectChatNote(null);
            DrawChatRegionButton.Focus();
        }

        UpdateChatNotePanel();
    }

    private void FinishChatAnnotation(object? sender, RoutedEventArgs args)
    {
        ResetChatAnnotation();
        DrawChatRegionButton.Focus();
    }

    private void ChatImageTapped(object? sender, TappedEventArgs args)
    {
        if (_selectedChatNote is not null)
        {
            FinishChatAnnotation(sender, args);
            return;
        }

        CloseChatImage();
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
            return;
        }

        ChatNoteCount.Text = notes.Count.ToString(CultureInfo.CurrentCulture);
        PreviousChatNoteButton.IsEnabled = notes.Count > 1;
        NextChatNoteButton.IsEnabled = notes.Count > 1;
        for (var i = 0; i < notes.Count; i++)
        {
            notes[i].Number = i + 1;
        }
    }
}