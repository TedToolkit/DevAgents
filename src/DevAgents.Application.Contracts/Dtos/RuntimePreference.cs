// -----------------------------------------------------------------------
// <copyright file="RuntimePreference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
    int? AgentExecutionTimeoutMinutes = null,
    bool AllowCreditsOverage = false)
{
    public const int DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS = 60;

    public const int DEFAULT_AGENT_EXECUTION_TIMEOUT_MINUTES = 10;

    public int EffectiveUsageRefreshIntervalSeconds
    {
        get
        {
            return UsageRefreshIntervalSeconds ?? DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
        }
    }

    public int EffectiveAgentExecutionTimeoutMinutes
    {
        get
        {
            return AgentExecutionTimeoutMinutes ?? DEFAULT_AGENT_EXECUTION_TIMEOUT_MINUTES;
        }
    }
}