// -----------------------------------------------------------------------
// <copyright file="CustomThemePalette.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record CustomThemePalette(
    AppearancePalette BasePalette = AppearancePalette.Slate,
    IReadOnlyDictionary<string, string>? Light = null,
    IReadOnlyDictionary<string, string>? Dark = null)
{
    public bool Equals(CustomThemePalette? other)
    {
        return other is not null
            && BasePalette == other.BasePalette
            && DictionaryEquals(Light, other.Light)
            && DictionaryEquals(Dark, other.Dark);
    }

    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(BasePalette);
        AddDictionaryHash(ref hash, Light);
        AddDictionaryHash(ref hash, Dark);
        return hash.ToHashCode();
    }

    public static bool IsValidHexColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var span = value.AsSpan().Trim();
        if (span.Length is not (7 or 9) || span[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < span.Length; i++)
        {
            if (!Uri.IsHexDigit(span[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsValid(CustomThemePalette? palette)
    {
        if (palette is null)
        {
            return true;
        }

        if (!Enum.IsDefined(palette.BasePalette) || palette.BasePalette == AppearancePalette.Custom)
        {
            return false;
        }

        return AreEntriesValid(palette.Light) && AreEntriesValid(palette.Dark);
    }

    private static bool AreEntriesValid(IReadOnlyDictionary<string, string>? entries)
    {
        if (entries is null)
        {
            return true;
        }

        foreach (var pair in entries)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > 64 || !IsValidHexColor(pair.Value))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DictionaryEquals(
        IReadOnlyDictionary<string, string>? left,
        IReadOnlyDictionary<string, string>? right)
    {
        var leftCount = left?.Count ?? 0;
        var rightCount = right?.Count ?? 0;
        if (leftCount != rightCount)
        {
            return false;
        }

        if (leftCount == 0 || left is null || right is null)
        {
            return true;
        }

        foreach (var pair in left)
        {
            if (!right.TryGetValue(pair.Key, out var value)
                || !string.Equals(pair.Value, value, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddDictionaryHash(ref HashCode hash, IReadOnlyDictionary<string, string>? entries)
    {
        if (entries is null || entries.Count == 0)
        {
            hash.Add(0);
            return;
        }

        hash.Add(entries.Count);
        foreach (var pair in entries.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            hash.Add(pair.Key, StringComparer.Ordinal);
            hash.Add(pair.Value, StringComparer.OrdinalIgnoreCase);
        }
    }
}