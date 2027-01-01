// -----------------------------------------------------------------------
// <copyright file="RuntimeService.Priority.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Runtimes;

public sealed partial class RuntimeService
{
    /// <summary>Updates open usage displays even when quota polling is disabled.</summary>
    private void SchedulePriorityExpiry(RuntimePreference preference)
    {
        var delay = Timeout.InfiniteTimeSpan;
        if (preference.Priority?.Temporary is { } pin)
        {
            var remaining = pin.ExpiresAt - _time.GetUtcNow();
            delay = TimeSpan.FromMilliseconds(Math.Clamp(Math.Ceiling(remaining.TotalMilliseconds), 1, int.MaxValue));
        }

        _priorityTimer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void NotifyPriorityExpiry()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        var current = State;
        if (current.Preference.Priority?.Temporary is not null)
        {
            SchedulePriorityExpiry(current.Preference);
            return;
        }

        Changed?.Invoke(this, new RuntimeStateChangedEventArgs(current));
    }

    private sealed record RoleCandidate(
        int Index, RuntimeAccountProfile Profile, RuntimeSnapshot Snapshot, RuntimePreference Preference,
        bool Preferred, UsageWindow? Window)
    {
        public string? Check(string? error, bool credits)
        {
            return RuntimeDispatchPolicy.Evaluate(
                Snapshot, Preference with { AllowCreditsOverage = credits, }, true, error, Profile);
        }

        public bool AllowsCredits
        {
            get
            {
                return Profile.AllowCreditsOverage ?? Preference.AllowCreditsOverage;
            }
        }
    }

    public AgentAssignmentPreview? PreviewAssignment(AgentRoleAssignment assignment, PreferredUsageWindow? proposedWindow = null)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        var state = State;
        var priority = state.Preference.Priority ?? new();
        if (proposedWindow is not null)
        {
            priority = priority with { Temporary = proposedWindow, };
        }

        var candidates = RankCandidates(assignment, state, priority, null);
        var included = candidates.FirstOrDefault(item => item.Check(state.PreferenceError, false) is null);
        var chosen = included ?? candidates.OrderBy(item => item.Index)
            .FirstOrDefault(item => item.AllowsCredits && item.Check(state.PreferenceError, true) is null);
        if (chosen is null)
        {
            return null;
        }

        return new(new(chosen.Profile.Id, chosen.Profile.Runtime, chosen.Preference.ModelId, chosen.Preference.ReasoningEffort),
            included?.Window, included?.Window is not null, included is null);
    }

    private RoleCandidate[] RankCandidates(
        AgentRoleAssignment assignment, RuntimeSettingsState state, ProviderPriority priority, IReadOnlySet<int>? excluded)
    {
        var now = _time.GetUtcNow();
        var candidates = assignment.ResolveCandidates();
        var resolved = new List<RoleCandidate>(candidates.Count);
        lock (_stateLock)
        {
            for (var i = 0; i < candidates.Count; i++)
            {
                if (excluded?.Contains(i) == true)
                {
                    continue;
                }

                var candidate = candidates[i];
                var profile = ResolveCandidateProfile(candidate, state);
                if (profile is null || state.AllRuntimes.FirstOrDefault(item => item.ProfileId == profile.Id) is not { } snapshot)
                {
                    continue;
                }

                var preference = RuntimeDispatchPolicy.NormalizePreference(snapshot, state.Preference with
                {
                    Runtime = candidate.Runtime ?? profile.Runtime,
                    ModelId = candidate.ModelId,
                    ReasoningEffort = candidate.ReasoningEffort,
                    SelectedProfileId = profile.Id,
                });
                var window = FindPriorityWindow(priority.Temporary, snapshot, preference.ModelId, now);
                resolved.Add(new(i, profile, snapshot, preference, profile.Runtime == priority.PreferredProvider, window));
            }
        }

        // Keep the original index for retries, even when the chosen fallback moves to the front.
        return resolved.OrderByDescending(item => item.Window is not null)
            .ThenByDescending(item => item.Preferred)
            .ThenBy(item => item.Index)
            .ToArray();
    }

    private static UsageWindow? FindPriorityWindow(
        PreferredUsageWindow? pin, RuntimeSnapshot snapshot, string? modelId, in DateTimeOffset now)
    {
        if (pin is null || snapshot.ProfileId != pin.ProfileId || pin.ExpiresAt <= now
            || !snapshot.EffectiveCapabilities.SupportsQuotaTelemetry
            || snapshot.Usage is not { State: ObservationState.Current, OrdinaryUsageAllowed: true, ObservedAt: { } observed, }
            || observed > now)
        {
            return null;
        }

        modelId ??= snapshot.Models.FirstOrDefault(model => model.IsDefault)?.Id;
        if (snapshot.Usage.AllowsPool(RuntimeUsage.PoolForModel(snapshot.Runtime, modelId)) is not true)
        {
            return null;
        }

        var windows = snapshot.Usage.Windows.Where(window => MatchesModel(snapshot.Runtime, modelId, window.Bucket)).ToArray();
        if (windows.Length == 0 || windows.Any(item => item.UsedPercent is not (>= 0 and < 100)
            || !string.Equals(item.Bucket, windows[0].Bucket, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        return windows.FirstOrDefault(window => window.Bucket == pin.Bucket
            && window.Name == pin.Name && window.ResetsAt == pin.ExpiresAt);
    }

    private static bool MatchesModel(RuntimeKind runtime, string? model, string bucket)
    {
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(bucket))
        {
            return false;
        }

        if (string.Equals(model, bucket, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return runtime switch
        {
            RuntimeKind.Codex => string.Equals(bucket, "codex", StringComparison.OrdinalIgnoreCase)
                && !model.Contains("spark", StringComparison.OrdinalIgnoreCase),
            RuntimeKind.Gemini or RuntimeKind.Antigravity => RuntimeUsage.PoolForModel(runtime, model) == RuntimeUsage.PoolForBucket(bucket)
                && (model.StartsWith("gemini", StringComparison.OrdinalIgnoreCase)
                    || RuntimeUsage.PoolForBucket(bucket) == RuntimeQuotaPool.ClaudeAndGpt),
            _ => false,
        };
    }
}