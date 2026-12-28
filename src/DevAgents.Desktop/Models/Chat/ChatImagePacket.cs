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
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Models;

internal sealed class ChatImagePacket
{
    private readonly List<ChatImage> _originals = [];

    private readonly List<(ChatImage Image, PixelRect[] Regions)> _maps = [];

    private ChatImagePacket(string draft, IReadOnlyList<ChatImageItem> items)
    {
        Draft = draft;
        var text = new StringBuilder(draft);
        foreach (var item in items)
        {
            _originals.Add(item.Image);
            if (item.Annotations.Count == 0)
            {
                continue;
            }

            if (_maps.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(draft))
                {
                    text.AppendLine().AppendLine();
                }

                text.AppendLine("Image annotations (original pixels from top left, x right, y down, end coordinates excluded)");
            }

            _maps.Add((item.Image, item.Annotations.Select(note => note.Bounds).ToArray()));
            var size = item.OriginalSize;
            var map = items.Count + _maps.Count;
            text.AppendLine(CultureInfo.InvariantCulture,
                $"Image {_originals.Count} ({size.Width} x {size.Height} px), numbered copy in attachment {map}");
            for (var index = 0; index < item.Annotations.Count; index++)
            {
                var note = item.Annotations[index];
                var box = note.Bounds;
                var position = DescribePosition(box, size);
                text.Append(CultureInfo.InvariantCulture,
                    $"  #{index + 1} {position} [x={box.X}..{box.Right}, y={box.Y}..{box.Bottom}] ").AppendLine(note.Text.Trim());
            }
        }

        Text = _maps.Count == 0 ? draft : text.ToString().TrimEnd();
    }

    public string Draft { get; }

    public string Text { get; }

    public static ChatImagePacket? Create(string draft, IReadOnlyList<ChatImageItem> items)
    {
        return items.Count == 0 ? null : new(draft, items);
    }

    private static string DescribePosition(in PixelRect box, in PixelSize size)
    {
        var x = (box.X + (box.Width / 2d)) / size.Width;
        var y = (box.Y + (box.Height / 2d)) / size.Height;
        var column = x switch { < 1d / 3 => "left", > 2d / 3 => "right", _ => "center", };
        var row = y switch { < 1d / 3 => "top", > 2d / 3 => "bottom", _ => "middle", };
        return $"{row}-{column}";
    }

    public async Task<IReadOnlyList<ChatImage>> RenderAsync(CancellationToken cancellationToken)
    {
        if (_maps.Count == 0)
        {
            return _originals;
        }

        return await Task.Run(() =>
        {
            var result = new List<ChatImage>(_originals);
            foreach (var (image, regions) in _maps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                result.Add(ChatImageRenderer.Draw(image, regions));
            }

            return result;
        }, cancellationToken).ConfigureAwait(false);
    }
}