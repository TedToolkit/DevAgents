// -----------------------------------------------------------------------
// <copyright file="VersionOrder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections;
using System.Globalization;

namespace DevAgents.Application.Updates;

/// <summary>SemVer 2 and 4-part daily version precedence (e.g. 2026.12.21.40, 2026.12.21.0 == 2026.12.21).</summary>
public sealed class VersionOrder : IComparer<string>, IComparer
{
    public static readonly VersionOrder Instance = new();

    public static bool IsPrerelease(string version)
    {
        return Label(version) is not null;
    }

    public static string? Label(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return Release(version.Trim()).Split('-', 2) is [_, var label,] ? label : null;
    }

    public static string ToVelopackVersion(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var released = Release(version.Trim());
        var split = released.Split('-', 2);
        var core = split[0];
        var prerelease = split.Length > 1 ? split[1] : null;
        var parts = core.Split('.');
        if (parts.Length == 4
            && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            && long.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var revision)
            && day < 100)
        {
            var minor = checked((month * 100) + day);
            var converted = string.Create(CultureInfo.InvariantCulture, $"{year}.{minor}.{revision}");
            return prerelease is null ? converted : $"{converted}-{prerelease}";
        }

        return released;
    }

    int IComparer.Compare(object? x, object? y)
    {
        return Compare(x as string, y as string);
    }

    public int Compare(string? x, string? y)
    {
        var (a, aLabel) = Parse(x ?? "");
        var (b, bLabel) = Parse(y ?? "");
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                return a[i].CompareTo(b[i]);
            }
        }

        if (aLabel is null || bLabel is null)
        {
            // A release is above its prereleases.
            return (aLabel is null).CompareTo(bLabel is null);
        }

        for (var i = 0; i < Math.Min(aLabel.Length, bLabel.Length); i++)
        {
            var order = CompareIdentifiers(aLabel[i], bLabel[i]);
            if (order != 0)
            {
                return order;
            }
        }

        return aLabel.Length.CompareTo(bLabel.Length);
    }

    private static int CompareIdentifiers(string a, string b)
    {
        var aNumber = a.Length > 0 && a.All(char.IsAsciiDigit);
        var bNumber = b.Length > 0 && b.All(char.IsAsciiDigit);
        if (aNumber && bNumber)
        {
            var aDigits = a.TrimStart('0');
            var bDigits = b.TrimStart('0');
            return aDigits.Length != bDigits.Length
                ? aDigits.Length.CompareTo(bDigits.Length)
                : string.CompareOrdinal(aDigits, bDigits);
        }

        if (aNumber != bNumber)
        {
            return aNumber ? -1 : 1;
        }

        return StringComparer.OrdinalIgnoreCase.Compare(a, b);
    }

    private static string Release(string version)
    {
        return version.Split('+', 2)[0];
    }

    private static (long[] Numbers, string[]? Label) Parse(string version)
    {
        var parts = Release(version.Trim()).Split('-', 2);
        var numbers = new long[4];
        var given = parts[0].Split('.');
        for (var i = 0; i < Math.Min(given.Length, numbers.Length); i++)
        {
            numbers[i] = long.TryParse(given[i], NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0;
        }

        return (numbers, parts.Length > 1 ? parts[1].Split('.') : null);
    }
}