// -----------------------------------------------------------------------
// <copyright file="RuntimePreference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record RuntimePreference(
    RuntimeKind Runtime = RuntimeKind.Codex,
    string? ModelId = null,
    string? ReasoningEffort = null,
    Guid? SelectedProfileId = null,
    IReadOnlyList<RuntimeAccountProfile>? Profiles = null,
    int? UsageRefreshIntervalSeconds = null,
    int? MaxConcurrentTasks = null,
    bool AllowCreditsOverage = false,
    int? MaxConcurrentReviews = null,
    ProviderPriority? Priority = null,
    int? MaxConcurrentAgents = null)
{
    public const int DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS = 60;

    public const int DEFAULT_MAX_CONCURRENT_AGENTS = 4;

    public const int DEFAULT_MAX_CONCURRENT_TASKS = 4;

    public const int DEFAULT_MAX_CONCURRENT_REVIEWS = 4;

    public int EffectiveUsageRefreshIntervalSeconds
    {
        get
        {
            return UsageRefreshIntervalSeconds ?? DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
        }
    }

    public int EffectiveMaxConcurrentAgents
    {
        get
        {
            return Math.Max(1, MaxConcurrentAgents ?? DEFAULT_MAX_CONCURRENT_AGENTS);
        }
    }

    public int EffectiveMaxConcurrentTasks
    {
        get
        {
            return Math.Max(1, MaxConcurrentTasks ?? DEFAULT_MAX_CONCURRENT_TASKS);
        }
    }

    public int EffectiveMaxConcurrentReviews
    {
        get
        {
            return Math.Max(1, MaxConcurrentReviews ?? DEFAULT_MAX_CONCURRENT_REVIEWS);
        }
    }
}