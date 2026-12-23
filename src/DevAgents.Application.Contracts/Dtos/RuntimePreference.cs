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
    IReadOnlyDictionary<string, string>? DisplayNames = null,
    Guid? SelectedProfileId = null,
    IReadOnlyList<RuntimeAccountProfile>? Profiles = null,
    int? UsageRefreshIntervalSeconds = null)
{
    public const int DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS = 60;

    public int EffectiveUsageRefreshIntervalSeconds
    {
        get
        {
            return UsageRefreshIntervalSeconds ?? DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
        }
    }

    public string? GetDisplayName(RuntimeKind runtime)
    {
        if (DisplayNames is null)
        {
            return null;
        }

        return DisplayNames.TryGetValue(runtime.ToString(), out var name) && !string.IsNullOrWhiteSpace(name)
            ? name.Trim()
            : null;
    }

    public RuntimePreference WithDisplayName(RuntimeKind runtime, string? displayName)
    {
        var next = DisplayNames is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(DisplayNames, StringComparer.Ordinal);
        var key = runtime.ToString();
        if (string.IsNullOrWhiteSpace(displayName))
        {
            next.Remove(key);
        }
        else
        {
            next[key] = displayName.Trim();
        }

        return this with { DisplayNames = next.Count > 0 ? next : null, };
    }
}