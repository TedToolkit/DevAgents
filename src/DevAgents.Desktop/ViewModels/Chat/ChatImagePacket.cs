// -----------------------------------------------------------------------
// <copyright file="ChatImagePacket.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using Avalonia;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed class ChatImagePacket
{
    private const string ANNOTATION_HEADER = "Image annotations (original pixels from top left, x right, y down, end coordinates excluded)";

    private ChatImagePacket(string draft, IReadOnlyList<ChatImageItem> items, int imageOffset)
    {
        Draft = draft;
        Originals = items.Select(item => item.Image).ToArray();
        if (!items.Any(item => item.Annotations.Count > 0))
        {
            Text = draft;
            return;
        }

        var text = new StringBuilder(draft);
        if (!string.IsNullOrWhiteSpace(draft))
        {
            text.AppendLine().AppendLine();
        }

        text.AppendLine(ANNOTATION_HEADER);
        for (var imageIndex = 0; imageIndex < items.Count; imageIndex++)
        {
            var item = items[imageIndex];
            if (item.Annotations.Count == 0)
            {
                continue;
            }

            var size = item.OriginalSize;
            text.AppendLine(CultureInfo.InvariantCulture, $"Image {imageOffset + imageIndex + 1} ({size.Width} x {size.Height} px)");
            for (var index = 0; index < item.Annotations.Count; index++)
            {
                var note = item.Annotations[index];
                var box = note.Bounds;
                var position = DescribePosition(box, size);
                text.Append(CultureInfo.InvariantCulture,
                    $"  #{index + 1} {position} [x={box.X}..{box.Right}, y={box.Y}..{box.Bottom}] ").AppendLine(note.Text.Trim());
            }
        }

        Text = text.ToString().TrimEnd();
    }

    public IReadOnlyList<ChatImage> Originals { get; }

    public string Draft { get; }

    public string Text { get; }

    internal static string DisplayText(string text)
    {
        // Keep the original pixel coordinates in the outgoing packet.
        var start = text.IndexOf(ANNOTATION_HEADER, StringComparison.Ordinal);
        if (start < 0)
        {
            return text;
        }

        var display = new StringBuilder(text[..start].TrimEnd());
        foreach (var line in text.AsSpan(start + ANNOTATION_HEADER.Length).EnumerateLines())
        {
            if (line.IsEmpty)
            {
                continue;
            }

            if (display.Length > 0)
            {
                display.AppendLine();
            }

            var coordinates = line.IndexOf(" [x=", StringComparison.Ordinal);
            var end = line.IndexOf("] ", StringComparison.Ordinal);
            if (line.StartsWith("  #", StringComparison.Ordinal) && coordinates > 0 && end > coordinates)
            {
                display.Append(line[2..coordinates]).Append(" · ").Append(line[(end + 2)..]);
            }
            else
            {
                display.Append(line);
            }
        }

        return display.ToString();
    }

    public static ChatImagePacket? Create(string draft, IReadOnlyList<ChatImageItem> items, int imageOffset = 0)
    {
        return items.Count == 0 ? null : new(draft, items, imageOffset);
    }

    private static string DescribePosition(in PixelRect box, in PixelSize size)
    {
        var x = (box.X + (box.Width / 2d)) / size.Width;
        var y = (box.Y + (box.Height / 2d)) / size.Height;
        var column = x switch { < 1d / 3 => "left", > 2d / 3 => "right", _ => "center", };
        var row = y switch { < 1d / 3 => "top", > 2d / 3 => "bottom", _ => "middle", };
        return $"{row}-{column}";
    }
}