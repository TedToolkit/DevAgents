// -----------------------------------------------------------------------
// <copyright file="CodexUsageMapping.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

using JKToolKit.CodexSDK.AppServer;

namespace DevAgents.Infrastructure.Agents;

internal static class CodexUsageMapping
{
    public static RuntimeUsage Map(AccountRateLimitsReadResult result, in DateTimeOffset observedAt)
    {
        var windows = new List<UsageWindow>();
        if (result.RateLimitsByLimitId is { Count: > 0, } buckets)
        {
            foreach (var bucket in buckets)
            {
                AddWindows(windows, bucket.Key, bucket.Value);
            }
        }
        else
        {
            AddWindows(windows, "codex", result.RateLimits);
        }

        var included = result.OrdinaryUsageAllowed;
        if (result.RateLimitsByLimitId is { } limits && limits.TryGetValue("codex", out var ordinary))
        {
            included ??= ReadReached(ordinary) ? false : null;
        }

        included ??= ReadReached(result.RateLimits) ? false : null;
        var paidExcluded = !string.IsNullOrWhiteSpace(result.AccountId) && HasZeroSpendCap(result.RateLimits);
        RuntimeCredits? credits = null;
        if (result.RateLimitsByLimitId is { Count: > 0, } mapped)
        {
            var hasPrimary = mapped.TryGetValue("codex", out var primary);
            paidExcluded &= hasPrimary && HasZeroSpendCap(primary)
                && !mapped.Values.Any(bucket => HasConflictingPaidEvidence(bucket));
            if (hasPrimary)
            {
                credits = ReadCredits(primary);
            }
        }

        credits ??= ReadCredits(result.RateLimits);

        return new(windows.Count > 0 ? ObservationState.Current : ObservationState.Unknown,
            observedAt, windows, included, paidExcluded, observedAt, credits);
    }

    internal static RuntimeCredits? ReadCredits(in JsonElement bucket)
    {
        if (!TryProperty(bucket, "credits", out var credits) || credits.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var hasCredits = TryProperty(credits, "hasCredits", out var hc) && hc.ValueKind == JsonValueKind.True;
        var isUnlimited = TryProperty(credits, "unlimited", out var ul) && ul.ValueKind == JsonValueKind.True;
        decimal? balance = TryProperty(credits, "balance", out var balanceElement)
            ? TryReadDecimal(balanceElement)
            : null;
        var spendBlocked = (TryProperty(bucket, "spendControlReached", out var reached)
                && reached.ValueKind == JsonValueKind.True)
            || (TryProperty(bucket, "individualLimit", out var limit)
                && TryProperty(limit, "limit", out var amount)
                && IsZero(amount));

        var effectiveHasCredits = isUnlimited || (balance is { } b ? b > 0m : hasCredits);
        bool? overageEnabled = null;
        if (spendBlocked)
        {
            overageEnabled = false;
        }
        else if (effectiveHasCredits)
        {
            overageEnabled = true;
        }

        return new(effectiveHasCredits, isUnlimited, balance, overageEnabled);
    }

    public static bool HasConflictingPaidEvidence(in JsonElement bucket)
    {
        if (TryProperty(bucket, "credits", out var credits))
        {
            if ((TryProperty(credits, "hasCredits", out var available) && available.ValueKind == JsonValueKind.True)
                || (TryProperty(credits, "unlimited", out var unlimited) && unlimited.ValueKind == JsonValueKind.True)
                || (TryProperty(credits, "balance", out var balance) && balance.ValueKind != JsonValueKind.Null && !IsZero(balance)))
            {
                return true;
            }
        }

        return TryProperty(bucket, "individualLimit", out var limit)
            && (limit.ValueKind == JsonValueKind.Null || !TryProperty(limit, "limit", out var amount) || !IsZero(amount)
                || !TryProperty(bucket, "spendControlReached", out var reached) || reached.ValueKind != JsonValueKind.True);
    }

    public static bool ShouldInterruptIncludedOnlyRun(in JsonElement rateLimits)
    {
        if (!HasConflictingPaidEvidence(rateLimits))
        {
            return false;
        }

        if (ReadReached(rateLimits))
        {
            return true;
        }

        var hasPrimary = TryReadUsedPercent(rateLimits, "primary", out var primaryUsed);
        var hasSecondary = TryReadUsedPercent(rateLimits, "secondary", out var secondaryUsed);
        if (!hasPrimary && !hasSecondary)
        {
            return true;
        }

        return (hasPrimary && primaryUsed >= 100d) || (hasSecondary && secondaryUsed >= 100d);
    }

    private static bool TryReadUsedPercent(in JsonElement rateLimits, string key, out double usedPercent)
    {
        usedPercent = 0;
        return TryProperty(rateLimits, key, out var window)
            && TryProperty(window, "usedPercent", out var percent)
            && percent.ValueKind == JsonValueKind.Number
            && percent.TryGetDouble(out usedPercent)
            && double.IsFinite(usedPercent);
    }

    private static bool ReadReached(in JsonElement bucket)
    {
        return TryProperty(bucket, "rateLimitReachedType", out var reached) && reached.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(reached.GetString());
    }

    /// <summary>Determines whether native policy establishes an enforceable zero spend cap.</summary>
    private static bool HasZeroSpendCap(in JsonElement bucket)
    {
        if (!TryProperty(bucket, "spendControlReached", out var reached) || reached.ValueKind != JsonValueKind.True
            || !TryProperty(bucket, "individualLimit", out var limit)
            || !TryProperty(limit, "limit", out var amount)
            || !IsZero(amount) || !TryProperty(bucket, "credits", out var credits)
            || !TryProperty(credits, "hasCredits", out var hasCredits) || hasCredits.ValueKind != JsonValueKind.False
            || !TryProperty(credits, "unlimited", out var unlimited) || unlimited.ValueKind != JsonValueKind.False)
        {
            return false;
        }

        return !TryProperty(credits, "balance", out var balance) || IsZero(balance);
    }

    private static decimal? TryReadDecimal(in JsonElement amount)
    {
        return amount.ValueKind switch
        {
            JsonValueKind.Number when amount.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(
                amount.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var number) => number,
            _ => null,
        };
    }

    private static bool IsZero(in JsonElement amount)
    {
        return TryReadDecimal(amount) == 0m;
    }

    private static void AddWindows(List<UsageWindow> windows, string bucket, in JsonElement value)
    {
        var name = ReadString(value, "limitName") ?? bucket;
        AddWindow(windows, bucket, name, value, "primary");
        AddWindow(windows, bucket, name, value, "secondary");
    }

    private static void AddWindow(List<UsageWindow> windows, string bucket, string name, in JsonElement value, string key)
    {
        if (!TryProperty(value, key, out var window) || window.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        double? used = TryProperty(window, "usedPercent", out var percent) && percent.ValueKind == JsonValueKind.Number
            && percent.TryGetDouble(out var fraction) && double.IsFinite(fraction) && fraction >= 0 ? fraction : null;
        int? minutes = TryProperty(window, "windowDurationMins", out var duration) && duration.ValueKind == JsonValueKind.Number
            && duration.TryGetInt32(out var length) && length > 0 ? length : null;
        DateTimeOffset? reset = null;
        if (TryProperty(window, "resetsAt", out var expires) && expires.ValueKind == JsonValueKind.Number
            && expires.TryGetInt64(out var unix)
            && unix is >= -62135596800 and <= 253402300799)
        {
            reset = DateTimeOffset.FromUnixTimeSeconds(unix);
        }

        windows.Add(new UsageWindow(bucket, $"{name} ({key})", used, minutes, reset));
    }

    private static string? ReadString(in JsonElement value, string name)
    {
        return TryProperty(value, name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
    }

    private static bool TryProperty(in JsonElement value, string name, out JsonElement property)
    {
        property = default;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out property);
    }
}