// -----------------------------------------------------------------------
// <copyright file="ChatImageRenderer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;

using DevAgents.Application.Contracts.Dtos;

using SkiaSharp;

namespace DevAgents.Desktop.Services;

internal static class ChatImageRenderer
{
    public static PixelSize GetSize(ChatImage image)
    {
        var info = SKBitmap.DecodeBounds(image.Content.Span);
        if (info.Width <= 0 || info.Height <= 0)
        {
            throw new InvalidDataException(Localization.Chat.InvalidImage);
        }

        return new(info.Width, info.Height);
    }

    public static ChatImage Draw(ChatImage image, IReadOnlyList<PixelRect> regions)
    {
        using var source = SKImage.FromEncodedData(image.Content.ToArray())
            ?? throw new InvalidDataException(Localization.Chat.InvalidImage);

        // Keep the extra PNG below the attachment limit even for high entropy RGBA images.
        var scale = Math.Min(1.0, 1500.0 / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.DrawImage(source, new SKRect(0, 0, width, height), new SKSamplingOptions(SKFilterMode.Linear));
        using var outline = new SKPaint() { IsAntialias = true, Style = SKPaintStyle.Stroke, };
        using var fill = new SKPaint() { Color = new(195, 45, 10), IsAntialias = true, };
        using var label = new SKPaint() { Color = SKColors.White, IsAntialias = true, };
        using var font = new SKFont(SKTypeface.Default, Math.Clamp(Math.Min(width, height) / 32f, 12, 26));
        var sx = (float)width / source.Width;
        var sy = (float)height / source.Height;
        for (var index = 0; index < regions.Count; index++)
        {
            var box = regions[index];
            var rect = new SKRect(box.X * sx, box.Y * sy, box.Right * sx, box.Bottom * sy);
            outline.Color = SKColors.White;
            outline.StrokeWidth = 5;
            canvas.DrawRect(rect, outline);
            outline.Color = fill.Color;
            outline.StrokeWidth = 3;
            canvas.DrawRect(rect, outline);
            var number = (index + 1).ToString(CultureInfo.InvariantCulture);
            var w = font.MeasureText(number) + 10;
            var h = font.Size + 8;
            var x = Math.Max(0, Math.Min(rect.Left, width - w));
            var y = rect.Top >= h ? rect.Top - h : Math.Max(0, Math.Min(rect.Top, height - h));
            canvas.DrawRoundRect(new SKRect(x, y, x + w, y + h), 4, 4, fill);
            canvas.DrawText(number, x + 5, y + font.Size + 2, SKTextAlign.Left, font, label);
        }

        using var snapshot = surface.Snapshot();
        using var png = snapshot.Encode(SKEncodedImageFormat.Png, 100) ?? throw new InvalidDataException(Localization.Chat.InvalidImage);
        return new("image/png", png.ToArray());
    }
}