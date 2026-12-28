// -----------------------------------------------------------------------
// <copyright file="ChatRegionEdit.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Layout;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

/// <summary>One pointer gesture, always measured from its original pixels to avoid rounding drift.</summary>
internal sealed class ChatRegionEdit(
    ChatImageAnnotation note, Point start, HorizontalAlignment horizontal, VerticalAlignment vertical)
{
    private readonly PixelRect _initial = note.Bounds;

    public ChatImageAnnotation Note { get; } = note;

    public bool HasMoved { get; private set; }

    public void Update(in Point point, in Size view, in PixelSize image)
    {
        var delta = point - start;
        if (view.Width <= 0 || view.Height <= 0 || (!HasMoved && Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) < 3))
        {
            return;
        }

        HasMoved = true;
        var dx = (int)Math.Round(delta.X * image.Width / view.Width);
        var dy = (int)Math.Round(delta.Y * image.Height / view.Height);
        if (horizontal == HorizontalAlignment.Center && vertical == VerticalAlignment.Center)
        {
            var x = Math.Clamp(_initial.X + dx, 0, image.Width - _initial.Width);
            var y = Math.Clamp(_initial.Y + dy, 0, image.Height - _initial.Height);
            Note.Bounds = new(x, y, _initial.Width, _initial.Height);
            return;
        }

        var minWidth = Math.Clamp((int)Math.Ceiling(12 * image.Width / view.Width), 1, _initial.Width);
        var minHeight = Math.Clamp((int)Math.Ceiling(12 * image.Height / view.Height), 1, _initial.Height);
        var left = horizontal == HorizontalAlignment.Left
            ? Math.Clamp(_initial.X + dx, 0, _initial.Right - minWidth) : _initial.X;
        var right = horizontal == HorizontalAlignment.Right
            ? Math.Clamp(_initial.Right + dx, _initial.X + minWidth, image.Width) : _initial.Right;
        var top = vertical == VerticalAlignment.Top
            ? Math.Clamp(_initial.Y + dy, 0, _initial.Bottom - minHeight) : _initial.Y;
        var bottom = vertical == VerticalAlignment.Bottom
            ? Math.Clamp(_initial.Bottom + dy, _initial.Y + minHeight, image.Height) : _initial.Bottom;
        Note.Bounds = new(left, top, right - left, bottom - top);
    }

    public void Cancel()
    {
        Note.Bounds = _initial;
    }
}