// -----------------------------------------------------------------------
// <copyright file="DesktopWindow.Images.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Buffers.Binary;
using System.Numerics;

using Hexa.NET.ImGui;
using Hexa.NET.SDL3;

namespace DevAgents.ImGui.Controls;

public sealed unsafe partial class DesktopWindow
{
    private readonly List<(string Path, Vector2 Position)> _drops = [];

    private readonly Dictionary<ReadOnlyMemory<byte>, (SDLTexturePtr Texture, Vector2 Size)> _previews = [];

    private readonly HashSet<ReadOnlyMemory<byte>> _visible = [];

    private SDLRendererPtr _renderer;

    public IReadOnlyList<(string Path, Vector2 Position)> Drops
    {
        get
        {
            return _drops;
        }
    }

    public bool TryPreview(in ReadOnlyMemory<byte> content, out ImTextureRef texture, out Vector2 size)
    {
        _visible.Add(content);
        if (!_previews.TryGetValue(content, out var entry))
        {
            entry = Decode(content.Span);
            _previews.Add(content, entry);
        }

        size = entry.Size;
        texture = new(null, new(entry.Texture.Handle));
        return !entry.Texture.IsNull;
    }

    private (SDLTexturePtr Texture, Vector2 Size) Decode(in ReadOnlySpan<byte> data)
    {
        // Limit decompressed memory before handing a PNG to the native decoder.
        if (data.Length < 24 || BinaryPrimitives.ReadUInt64BigEndian(data) != 0x89504E470D0A1A0A)
        {
            return default;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(data[16..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(data[20..]);
        if (width is 0 or > 8192 || height is 0 or > 8192 || (long)width * height > 16_777_216)
        {
            return default;
        }

        fixed (byte* pixels = data)
        {
            var stream = SDL.IOFromConstMem(pixels, (nuint)data.Length);
            if (stream.IsNull)
            {
                return default;
            }

            var surface = SDL.LoadPNGIO(stream, true);
            if (surface.IsNull)
            {
                return default;
            }

            try
            {
                return (SDL.CreateTextureFromSurface(_renderer, surface), new(surface.W, surface.H));
            }
            finally
            {
                SDL.DestroySurface(surface);
            }
        }
    }

    private void ReleasePreviews(bool all)
    {
        if (all)
        {
            _visible.Clear();
        }

        if (_previews.Count != _visible.Count)
        {
            foreach (var key in _previews.Keys.Where(key => !_visible.Contains(key)).ToArray())
            {
                var texture = _previews[key].Texture;
                if (!texture.IsNull)
                {
                    SDL.DestroyTexture(texture);
                }

                _previews.Remove(key);
            }
        }

        _visible.Clear();
    }
}