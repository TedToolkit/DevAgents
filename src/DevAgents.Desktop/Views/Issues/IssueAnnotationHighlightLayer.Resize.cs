// -----------------------------------------------------------------------
// <copyright file="IssueAnnotationHighlightLayer.Resize.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class IssueAnnotationHighlightLayer
{
    private static readonly Cursor _handleCursor = new(StandardCursorType.SizeWestEast);

    private readonly DispatcherTimer _scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(50), };

    private ResizeGesture? _resize;

    private void UpdateHandles()
    {
        foreach (var handle in Children.Where(child => child.Classes.Contains("chatHandle")).ToArray())
        {
            _ = Children.Remove(handle);
        }

        if (DataContext is not WorkspaceBrowserViewModel { CanEditIssueAnnotations: true, })
        {
            return;
        }

        foreach (var marker in _highlights.Where(item => item.Annotation.IsSelected))
        {
            if (marker.StartsRange)
            {
                AddHandle(marker, true);
            }

            if (marker.EndsRange)
            {
                AddHandle(marker, false);
            }
        }
    }

    private void AddHandle(Highlight marker, bool start)
    {
        var handle = new Border()
        {
            DataContext = marker.Annotation,
            Cursor = _handleCursor,
            Child = new Border(),
            ZIndex = 3,
        };
        handle.Classes.Add("chatHandle");
        handle.Classes.Add(start ? "issueRangeStart" : "issueRangeEnd");
        handle.PointerPressed += BeginResize;
        var x = start ? marker.Bounds.Left - 3 : marker.Bounds.Right + 3;
        SetLeft(handle, Math.Clamp(x - 8, 0, Math.Max(0, Bounds.Width - 16)));
        SetTop(handle, marker.Bounds.Center.Y - 8);
        Children.Add(handle);
    }

    private void BeginResize(object? sender, PointerPressedEventArgs args)
    {
        if (_resize is not null || sender is not Border { DataContext: IssueAnnotationCommentViewModel note, } handle
            || !args.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || DataContext is not WorkspaceBrowserViewModel { CanEditIssueAnnotations: true, })
        {
            return;
        }

        var map = BuildMap();
        if (Resolve(map, note) is not { } original)
        {
            return;
        }

        _resize = new(note, args.Pointer, map, original, handle.Classes.Contains("issueRangeStart"), args.GetPosition(this));
        _ = Focus();
        args.Pointer.Capture(this);
        _scrollTimer.Tick += ScrollDuringResize;
        _scrollTimer.Start();
        args.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_resize is not { } edit || e.Pointer != edit.Pointer)
        {
            return;
        }

        PreviewRange(edit, e.GetPosition(this));
        e.Handled = true;
    }

    private void ScrollDuringResize(object? sender, EventArgs args)
    {
        if (_resize is not { } edit || _document?.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is not { } viewer)
        {
            return;
        }

        var y = edit.Position.Y;
        if (!edit.Moved || (y >= REFERENCE_GAP + 5 && y <= Bounds.Height - 6))
        {
            return;
        }

        var step = y < REFERENCE_GAP + 5 ? -12 : 12;
        viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y + step);
        PreviewRange(edit, edit.Position);
    }

    private void PreviewRange(ResizeGesture edit, in Point point)
    {
        edit.Moved |= double.Hypot(point.X - edit.Pressed.X, point.Y - edit.Pressed.Y) >= 3;
        if (!edit.Moved)
        {
            return;
        }

        edit.Position = point;
        if (edit.Map.OffsetAt(point, this, true) is not { } offset)
        {
            return;
        }

        var text = edit.Map.Text;
        var start = edit.StartHandle ? offset : edit.Original.Start;
        var end = edit.StartHandle ? edit.Original.Start + edit.Original.Length : offset;
        while (start < end && text[start] == ' ')
        {
            start++;
        }

        while (start < end && text[end - 1] == ' ')
        {
            end--;
        }

        if (end <= start || edit.Range == (start, end - start))
        {
            return;
        }

        edit.Range = (start, end - start);
        Refresh();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_resize is not { } edit || edit.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        PreviewRange(edit, e.GetPosition(this));
        EndResize(edit);
        if (edit.Range != edit.Original && DataContext is WorkspaceBrowserViewModel model)
        {
            var quote = edit.Map.Text.Substring(edit.Range.Start, edit.Range.Length);
            model.IssueAnnotations.ResizeComment(edit.Note, quote, edit.Range.Start);
            ResetSpacing();
        }

        Refresh();
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_resize?.Pointer != e.Pointer)
        {
            return;
        }

        _ = CancelResize();
    }

    internal bool CancelResize()
    {
        if (_resize is not { } edit)
        {
            return false;
        }

        EndResize(edit);
        Refresh();
        return true;
    }

    private void EndResize(ResizeGesture edit)
    {
        _resize = null;
        _scrollTimer.Stop();
        _scrollTimer.Tick -= ScrollDuringResize;
        if (edit.Pointer.Captured != this)
        {
            return;
        }

        edit.Pointer.Capture(null);
    }

    private sealed record ResizeGesture(IssueAnnotationCommentViewModel Note, IPointer Pointer, TextMap Map,
        (int Start, int Length) Original, bool StartHandle, Point Pressed)
    {
        public bool Moved { get; set; }

        public Point Position { get; set; } = Pressed;

        public (int Start, int Length) Range { get; set; } = Original;
    }
}