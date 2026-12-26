// -----------------------------------------------------------------------
// <copyright file="UsageRingLayout.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record UsageRingLayout(
    bool IsSplit,
    double? PrimaryPercent,
    double? SecondaryPercent,
    UsageWindow? PrimaryWindow,
    UsageWindow? SecondaryWindow)
{
    public static UsageRingLayout FromWindows(IReadOnlyList<UsageWindow> windows)
    {
        if (windows.Count == 0)
        {
            return new(false, null, null, null, null);
        }

        return FromBucketWindows(SelectPrimaryBucketWindows(windows));
    }

    public static UsageRingLayout FromBucketWindows(IReadOnlyList<UsageWindow> bucketWindows)
    {
        if (bucketWindows.Count == 0)
        {
            return new(false, null, null, null, null);
        }

        if (bucketWindows.Count == 1)
        {
            var single = bucketWindows[0];
            return new(false, RemainingPercent(single.UsedPercent), null, single, null);
        }

        var fiveHour = bucketWindows
            .Where(window => window.DurationMinutes is >= 240 and <= 360)
            .OrderBy(window => window.DurationMinutes ?? int.MaxValue)
            .FirstOrDefault()
            ?? bucketWindows
                .OrderBy(window => window.DurationMinutes ?? int.MaxValue)
                .First();

        var secondary = bucketWindows
            .Where(window => !ReferenceEquals(window, fiveHour))
            .OrderByDescending(window => window.DurationMinutes ?? -1)
            .First();

        return new(true, RemainingPercent(fiveHour.UsedPercent), RemainingPercent(secondary.UsedPercent), fiveHour, secondary);
    }

    internal static double? RemainingPercent(double? usedPercent)
    {
        return usedPercent is { } used && double.IsFinite(used)
            ? Math.Clamp(100.0 - used, 0, 100)
            : null;
    }

    private static IReadOnlyList<UsageWindow> SelectPrimaryBucketWindows(IReadOnlyList<UsageWindow> windows)
    {
        var buckets = windows.GroupBy(window => window.Bucket, StringComparer.OrdinalIgnoreCase).ToArray();
        if (buckets.Length <= 1)
        {
            return windows;
        }

        var preferred = buckets.FirstOrDefault(group =>
            group.Key.Contains("gemini", StringComparison.OrdinalIgnoreCase)
            || group.Key.Contains("codex", StringComparison.OrdinalIgnoreCase))
            ?? buckets[0];
        return preferred.ToArray();
    }
}