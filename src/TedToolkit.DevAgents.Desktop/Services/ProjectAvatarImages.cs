// -----------------------------------------------------------------------
// <copyright file="ProjectAvatarImages.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Avalonia.Media.Imaging;

namespace TedToolkit.DevAgents.Desktop.Services;

internal static class ProjectAvatarImages
{
    private static readonly ConditionalWeakTable<byte[], DecodedAvatar> _images = [];

    public static Bitmap? Get(ReadOnlyMemory<byte>? data)
    {
        if (data is not { Length: > 0, } bytes)
        {
            return null;
        }

        return MemoryMarshal.TryGetArray(bytes, out var segment) && segment.Array is { } buffer && segment.Count == buffer.Length
            ? _images.GetValue(buffer, Decode).Bitmap : Decode(bytes.ToArray()).Bitmap;
    }

    private static DecodedAvatar Decode(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data, false);
            return new(Bitmap.DecodeToWidth(stream, 64));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException
            or NotSupportedException)
        {
            return new(null);
        }
    }

    private sealed record DecodedAvatar(Bitmap? Bitmap);
}