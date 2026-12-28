// -----------------------------------------------------------------------
// <copyright file="ChatViewTransition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Draws the shared chat element independently from the fading workspace and tools.</summary>
internal sealed class ChatViewTransition : Control
{
    private readonly Pen _outline = new(ThemeBrushes.StatusInfo);

    private readonly Pen _highlightOutline = new(ThemeBrushes.StatusInfo, 2);

    private double _zoom;

    private double _highlight;

    internal RenderTargetBitmap? Compact { get; set; }

    internal RenderTargetBitmap? Expanded { get; set; }

    internal Bitmap? Thumbnail { get; set; }

    internal Rect Origin { get; set; }

    internal Rect Destination { get; set; }

    internal bool IsImage { get; set; }

    internal double Radius { get; set; }

    internal void ShowFrame(double zoom)
    {
        var opacity = Compact is null ? Math.Min(1, zoom * 4) : 1;
        Opacity = Thumbnail is null ? opacity : Math.Min(1, (1 - zoom) * 4);
        _zoom = zoom;
        _highlight = 0;
        IsVisible = true;
        InvalidateVisual();
    }

    internal void ShowHighlight(in Rect origin, double opacity)
    {
        if (IsVisible && Origin == origin && _highlight == opacity)
        {
            return;
        }

        Origin = origin;
        _highlight = opacity;
        IsVisible = true;
        InvalidateVisual();
    }

    internal void ReleaseFrames()
    {
        Thumbnail = null;
        Opacity = 1;
        Compact?.Dispose();
        Expanded?.Dispose();
        Compact = null;
        Expanded = null;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var blue = ThemeBrushes.StatusInfo;
        if (_highlight > 0 && Origin.Width > 2 && Origin.Height > 2)
        {
            using var opacity = context.PushOpacity(_highlight);
            var outline = new RoundedRect(Origin.Deflate(1), Radius);
            using (context.PushOpacity(0.09))
            {
                context.DrawRectangle(blue, null, outline);
            }

            context.DrawRectangle(null, _highlightOutline, outline);
            return;
        }

        var compact = Compact;
        var expanded = Expanded;
        var thumbnail = Thumbnail;
        if (expanded is null && thumbnail is null)
        {
            return;
        }

        var canvas = new Rect(Bounds.Size);
        var backdrop = (Parent as Panel)?.Background ?? Brushes.Transparent;
        if (Origin == default || Destination == default)
        {
            if (compact is not null)
            {
                context.DrawImage(compact, canvas);
            }

            if (expanded is not null)
            {
                using var fade = context.PushOpacity(_zoom);
                context.DrawImage(expanded, canvas);
            }

            return;
        }

        var tint = Math.Min(1, _zoom * 1.4);
        if (compact is not null && tint < 1)
        {
            context.DrawImage(compact, canvas);
            context.DrawRectangle(backdrop, null, Origin, Radius, Radius);
        }

        using (context.PushOpacity(tint))
        {
            context.DrawRectangle(backdrop, null, canvas);
        }

        var frame = Interpolate(Origin, Destination, _zoom);
        var radius = Radius * (IsImage ? 1 - _zoom : 1);
        var shape = new RoundedRect(frame, radius);
        using (context.PushClip(shape))
        {
            // Reveal text at its native size. Images use the same centered crop as the thumbnail.
            if (thumbnail is not null)
            {
                context.DrawImage(thumbnail, Cover(new Rect(thumbnail.Size), frame.Size), frame);
            }
            else
            {
                var crop = IsImage ? Cover(Destination, frame.Size) : new Rect(Destination.Position, frame.Size);
                context.DrawImage(expanded!, crop, frame);
            }

            var mix = Math.Max(0, 1 - (_zoom * 4));
            if (mix > 0 && compact is not null && !IsImage)
            {
                using var blend = context.PushOpacity(mix);
                context.DrawImage(compact, Origin, new Rect(frame.Position, Origin.Size));
            }
        }

        using (context.PushOpacity(1 - _zoom))
        {
            context.DrawRectangle(null, _outline, shape);
        }

        // Only the final part of the motion brings in the image tools, gutters and other chrome.
        if (expanded is null || _zoom <= 0.75)
        {
            return;
        }

        using var reveal = context.PushOpacity((_zoom - 0.75) * 4);
        context.DrawImage(expanded, canvas);
    }

    internal static RenderTargetBitmap? Capture(Control source, double scaling)
    {
        var size = source.Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return null;
        }

        // Keep both frames bounded on high-DPI and ultrawide displays.
        var scale = Math.Min(scaling, Math.Min(1600 / size.Width, 1000 / size.Height));
        var snapshot = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
        try
        {
            snapshot.Render(source);
            return snapshot;
        }
        catch (InvalidOperationException)
        {
            snapshot.Dispose();
            return null;
        }
    }

    internal static Rect Interpolate(in Rect from, in Rect to, double progress)
    {
        return new(from.X + ((to.X - from.X) * progress), from.Y + ((to.Y - from.Y) * progress),
            from.Width + ((to.Width - from.Width) * progress), from.Height + ((to.Height - from.Height) * progress));
    }

    internal static Rect Cover(in Rect source, in Size target)
    {
        var scale = Math.Min(source.Width / target.Width, source.Height / target.Height);
        var width = target.Width * scale;
        var height = target.Height * scale;
        return new(source.Center.X - (width / 2), source.Center.Y - (height / 2), width, height);
    }
}