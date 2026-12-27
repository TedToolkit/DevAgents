// -----------------------------------------------------------------------
// <copyright file="ProjectAvatarImages.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Security.Cryptography;

using Avalonia.Media.Imaging;

namespace DevAgents.Desktop.Services;

internal static class ProjectAvatarImages
{
    private const int MAX_CACHED_AVATARS = 512;

    private static readonly ConcurrentDictionary<string, Bitmap?> _images = new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, Bitmap?> _accountImages = new(StringComparer.Ordinal);

    public static Bitmap? GetBase64(string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return null;
        }

        if (_accountImages.TryGetValue(data, out var cached))
        {
            return cached;
        }

        if (_accountImages.Count >= MAX_CACHED_AVATARS)
        {
            _accountImages.Clear();
        }

        return _accountImages.GetOrAdd(data, DecodeBase64);
    }

    private static Bitmap? DecodeBase64(string data)
    {
        try
        {
            return Decode(Convert.FromBase64String(data));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static Bitmap? Get(ReadOnlyMemory<byte>? data)
    {
        if (data is not { Length: > 0, } bytes)
        {
            return null;
        }

        var key = Convert.ToHexString(SHA256.HashData(bytes.Span));
        if (_images.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_images.Count >= MAX_CACHED_AVATARS)
        {
            _images.Clear();
        }

        return _images.GetOrAdd(key, _ => Decode(bytes.ToArray()));
    }

    private static Bitmap? Decode(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data, false);
            return Bitmap.DecodeToWidth(stream, 64);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException
            or NotSupportedException)
        {
            return null;
        }
    }
}