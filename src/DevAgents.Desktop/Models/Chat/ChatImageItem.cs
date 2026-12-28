// -----------------------------------------------------------------------
// <copyright file="ChatImageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;

using Avalonia;
using Avalonia.Media.Imaging;

using DevAgents.Application.Contracts.Dtos;

using SkiaSharp;

namespace DevAgents.Desktop.Models;

internal sealed class ChatImageItem(ChatImage image, Bitmap preview)
{
    private PixelSize? _originalSize;

    public PixelSize OriginalSize
    {
        get
        {
            if (_originalSize is { } size)
            {
                return size;
            }

            var info = SKBitmap.DecodeBounds(Image.Content.Span);
            if (info.Width <= 0 || info.Height <= 0)
            {
                throw new InvalidDataException(Localization.Chat.InvalidImage);
            }

            _originalSize = new(info.Width, info.Height);
            return _originalSize.Value;
        }
    }

    public ObservableCollection<ChatImageAnnotation> Annotations { get; } = [];

    public ChatImage Image { get; } = image;

    public Bitmap Preview { get; } = preview;
}