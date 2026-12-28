// -----------------------------------------------------------------------
// <copyright file="RuntimeUsage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimeUsage(
    ObservationState State, DateTimeOffset? ObservedAt, IReadOnlyList<UsageWindow> Windows,
    bool? OrdinaryUsageAllowed, bool PaidFallbackExcluded, DateTimeOffset? BillingObservedAt = null,
    RuntimeCredits? Credits = null)
{
    public IReadOnlyList<RuntimeQuotaPool> LimitedPools { get; init; } = [];

    public bool HasSeparateGeminiPools()
    {
        return Windows.Any(item => PoolForBucket(item.Bucket) == RuntimeQuotaPool.Gemini)
            && Windows.Any(item => PoolForBucket(item.Bucket) == RuntimeQuotaPool.ClaudeAndGpt);
    }

    public bool HasAvailableWindows(RuntimeQuotaPool pool)
    {
        var matched = false;
        foreach (var window in Windows)
        {
            if (PoolForBucket(window.Bucket) != pool)
            {
                continue;
            }

            if (window.UsedPercent is not (>= 0 and < 99.9))
            {
                return false;
            }

            matched = true;
        }

        return matched;
    }

    public static RuntimeQuotaPool PoolForModel(RuntimeKind runtime, string? modelId)
    {
        if (runtime is not (RuntimeKind.Gemini or RuntimeKind.Antigravity))
        {
            return RuntimeQuotaPool.Default;
        }

        return modelId?.StartsWith("claude", StringComparison.OrdinalIgnoreCase) is true
            || modelId?.StartsWith("gpt", StringComparison.OrdinalIgnoreCase) is true
            ? RuntimeQuotaPool.ClaudeAndGpt
            : RuntimeQuotaPool.Gemini;
    }

    public static RuntimeQuotaPool PoolForBucket(string bucket)
    {
        ArgumentNullException.ThrowIfNull(bucket);
        if (bucket.Contains("claude", StringComparison.OrdinalIgnoreCase) || bucket.Contains("gpt", StringComparison.OrdinalIgnoreCase))
        {
            return RuntimeQuotaPool.ClaudeAndGpt;
        }

        return bucket.Contains("gemini", StringComparison.OrdinalIgnoreCase) ? RuntimeQuotaPool.Gemini : RuntimeQuotaPool.Default;
    }

    public bool? AllowsPool(RuntimeQuotaPool pool)
    {
        if (pool == RuntimeQuotaPool.Default || OrdinaryUsageAllowed is false)
        {
            return OrdinaryUsageAllowed;
        }

        if (LimitedPools.Contains(pool) || Windows.Any(item => PoolForBucket(item.Bucket) == pool && item.UsedPercent is >= 99.9))
        {
            return false;
        }

        return OrdinaryUsageAllowed;
    }
}