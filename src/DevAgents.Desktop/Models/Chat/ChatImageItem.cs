// -----------------------------------------------------------------------
// <copyright file="ChatImageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed class ChatImageItem(ChatImage image, Bitmap preview)
{
    public ChatImage Image { get; } = image;

    public Bitmap Preview { get; } = preview;
}