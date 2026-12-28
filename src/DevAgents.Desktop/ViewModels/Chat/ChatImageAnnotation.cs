// -----------------------------------------------------------------------
// <copyright file="ChatImageAnnotation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;

using CommunityToolkit.Mvvm.ComponentModel;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ChatImageAnnotation(PixelRect bounds) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Dimensions))]
    public partial PixelRect Bounds { get; internal set; } = bounds;

    [ObservableProperty]
    public partial int Number { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    public string Dimensions
    {
        get
        {
            return $"{Bounds.Width} × {Bounds.Height} px";
        }
    }

    public static PixelRect ToPixels(in Rect selection, in Size view, in PixelSize image)
    {
        var left = Math.Clamp((int)Math.Floor(selection.Left * image.Width / view.Width), 0, image.Width - 1);
        var top = Math.Clamp((int)Math.Floor(selection.Top * image.Height / view.Height), 0, image.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling(selection.Right * image.Width / view.Width), left + 1, image.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(selection.Bottom * image.Height / view.Height), top + 1, image.Height);
        return new(left, top, right - left, bottom - top);
    }
}