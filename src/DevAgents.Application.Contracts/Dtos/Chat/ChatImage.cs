// -----------------------------------------------------------------------
// <copyright file="ChatImage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>One in-memory attachment for the current turn. Never part of persisted chat history.</summary>
public sealed class ChatImage(string mediaType, ReadOnlyMemory<byte> content)
{
    public const int MAX_BYTES = 10 * 1024 * 1024;

    public string MediaType { get; } = mediaType is "image/png" or "image/jpeg" or "image/webp"
        ? mediaType
        : throw new ArgumentException("Select a PNG, JPEG or WebP image.", nameof(mediaType));

    public ReadOnlyMemory<byte> Content { get; } = content.Length is > 0 and <= MAX_BYTES
        ? content
        : throw new ArgumentException("Select an image up to 10 MB.", nameof(content));
}