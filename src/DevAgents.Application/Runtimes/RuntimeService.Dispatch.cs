// -----------------------------------------------------------------------
// <copyright file="RuntimeService.Dispatch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Runtimes;

public sealed partial class RuntimeService
{
    internal async Task<AgentRunRequest> PrepareRunAsync(
        string directory, string prompt, JsonElement? schema, string? credentialVariable, CancellationToken cancellationToken,
        AgentRoleAssignment? roleAssignment = null)
    {
        var (request, _) = await PrepareRunWithCandidateAsync(
            directory, prompt, schema, credentialVariable, cancellationToken, roleAssignment).ConfigureAwait(false);
        return request;
    }

    internal async Task<(AgentRunRequest Request, int CandidateIndex)> PrepareRunWithCandidateAsync(
        string directory, string prompt, JsonElement? schema, string? credentialVariable, CancellationToken cancellationToken,
        AgentRoleAssignment? roleAssignment = null, IReadOnlySet<int>? excludedCandidateIndices = null)
    {
        if (roleAssignment is null)
        {
            RuntimeAccountProfile targetProfile;
            bool isFresh;
            RuntimeSettingsState state;
            lock (_stateLock)
            {
                state = CreateState(_state.Preference, _state.PreferenceError);
                targetProfile = ResolveActiveProfile(state.Preference);
                isFresh = IsProfileDispatchFreshLocked(targetProfile.Id);
            }

            if (!isFresh)
            {
                state = await EnsureProfileFreshAsync(targetProfile, directory, credentialVariable, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (state.CanRunManually && state.Snapshot.AccountKey is not null)
            {
                var activeProfile = ResolveActiveProfileThreadSafe(state.Preference);
                var normalized = RuntimeDispatchPolicy.NormalizePreference(state.Snapshot, state.Preference);
                return (new AgentRunRequest(directory, prompt, normalized, state.Snapshot.AccountKey,
                    true, schema, credentialVariable, activeProfile.ProfileDirectory, Profile: activeProfile), 0);
            }

            if (state.Snapshot.Usage.OrdinaryUsageAllowed is false
                && state.PreferenceError is null
                && await TryFindHealthyFallbackAsync(
                    state, directory, credentialVariable, targetProfile.Id, cancellationToken).ConfigureAwait(false) is { } fallback)
            {
                LogRuntimeFallback(state.Snapshot.Runtime, fallback.Snapshot.Runtime);
                var normalizedFallback = RuntimeDispatchPolicy.NormalizePreference(fallback.Snapshot, fallback.Preference);
                return (new AgentRunRequest(directory, prompt, normalizedFallback, fallback.Snapshot.AccountKey!,
                    true, schema, credentialVariable, fallback.Profile.ProfileDirectory, Profile: fallback.Profile), 0);
            }

            throw new InvalidOperationException(state.DispatchDiagnostic ?? "Runtime execution is unavailable.");
        }

        var currentState = State;
        if (currentState.PreferenceError is not null)
        {
            throw new InvalidOperationException(currentState.PreferenceError);
        }

        var candidates = roleAssignment.ResolveCandidates();
        RuntimeAccountProfile firstProfile;
        lock (_stateLock)
        {
            firstProfile = ResolveCandidateProfile(candidates[0], currentState);
        }

        var primaryRuntime = candidates[0].Runtime ?? firstProfile.Runtime;
        var resolved = new List<(int Index, RuntimeAccountProfile Profile,
            RuntimeSnapshot Snapshot, RuntimePreference Preference)>(candidates.Count);
        var diagnostics = new List<string>(candidates.Count);

        // Pass 1: lazily probe each candidate only if reached and stale, preferring included usage before paid credits.
        for (var i = 0; i < candidates.Count; i++)
        {
            if (excludedCandidateIndices?.Contains(i) == true)
            {
                continue;
            }

            var candidate = candidates[i];
            RuntimeAccountProfile targetProfile;
            bool isFresh;
            lock (_stateLock)
            {
                targetProfile = ResolveCandidateProfile(candidate, currentState);
                isFresh = IsProfileDispatchFreshLocked(targetProfile.Id);
            }

            if (!isFresh)
            {
                currentState = await EnsureProfileFreshAsync(targetProfile, directory, credentialVariable, cancellationToken)
                    .ConfigureAwait(false);
            }

            var snapshot = currentState.AllRuntimes.FirstOrDefault(item => item.ProfileId == targetProfile.Id)
                ?? currentState.Snapshot;
            var rawPreference = currentState.Preference with
            {
                Runtime = candidate.Runtime ?? targetProfile.Runtime,
                ModelId = candidate.ModelId,
                ReasoningEffort = candidate.ReasoningEffort,
                SelectedProfileId = targetProfile.Id,
            };
            var effectivePreference = RuntimeDispatchPolicy.NormalizePreference(snapshot, rawPreference);
            var includedOnly = effectivePreference with { AllowCreditsOverage = false, };
            var diagnostic = RuntimeDispatchPolicy.Evaluate(
                snapshot, includedOnly, true, currentState.PreferenceError, targetProfile);
            if (diagnostic is null && snapshot.AccountKey is not null)
            {
                if (i > 0)
                {
                    LogRoleFallback(
                        roleAssignment.Role,
                        primaryRuntime,
                        includedOnly.Runtime,
                        includedOnly.ModelId ?? "Default");
                }

                return (new AgentRunRequest(directory, prompt, includedOnly, snapshot.AccountKey,
                    true, schema, credentialVariable, targetProfile.ProfileDirectory, Profile: targetProfile), i);
            }

            diagnostics.Add(diagnostic ?? "Runtime execution is unavailable.");
            resolved.Add((i, targetProfile, snapshot, effectivePreference));
        }

        // Pass 2: allow credits overage per candidate profile when enabled.
        foreach (var entry in resolved)
        {
            var allowOverage = entry.Profile.AllowCreditsOverage ?? currentState.Preference.AllowCreditsOverage;
            if (!allowOverage)
            {
                continue;
            }

            var candidatePreference = entry.Preference with { AllowCreditsOverage = true, };
            var diagnostic = RuntimeDispatchPolicy.Evaluate(
                entry.Snapshot, candidatePreference, true, currentState.PreferenceError, entry.Profile);
            if (diagnostic is null && entry.Snapshot.AccountKey is not null)
            {
                if (entry.Index > 0)
                {
                    LogRoleFallback(
                        roleAssignment.Role,
                        primaryRuntime,
                        candidatePreference.Runtime,
                        candidatePreference.ModelId ?? "Default");
                }

                return (new AgentRunRequest(directory, prompt, candidatePreference, entry.Snapshot.AccountKey,
                    true, schema, credentialVariable, entry.Profile.ProfileDirectory, Profile: entry.Profile), entry.Index);
            }
        }

        var firstPreference = resolved.FirstOrDefault().Preference ?? currentState.Preference;
        var combinedDiagnostic = diagnostics.Count switch
        {
            0 => "Runtime execution is unavailable.",
            1 => diagnostics[0],
            _ => string.Join(" ", diagnostics.Distinct(StringComparer.Ordinal)),
        };
        LogRoleDispatchRejected(roleAssignment.Role, firstPreference.Runtime,
            firstPreference.ModelId ?? "Default", combinedDiagnostic);
        throw new InvalidOperationException(combinedDiagnostic);
    }

    internal async Task<AgentRunRequest?> TryPrepareFallbackRunAsync(
        string directory, string prompt, JsonElement? schema, string? credentialVariable, Guid? failedProfileId,
        CancellationToken cancellationToken)
    {
        var state = State;
        if (state.PreferenceError is not null)
        {
            return null;
        }

        if (await TryFindHealthyFallbackAsync(
            state, directory, credentialVariable, failedProfileId, cancellationToken).ConfigureAwait(false) is not { } fallback)
        {
            return null;
        }

        LogRuntimeFallback(state.Snapshot.Runtime, fallback.Snapshot.Runtime);
        var normalizedFallback = RuntimeDispatchPolicy.NormalizePreference(fallback.Snapshot, fallback.Preference);
        return new AgentRunRequest(directory, prompt, normalizedFallback, fallback.Snapshot.AccountKey!,
            true, schema, credentialVariable, fallback.Profile.ProfileDirectory, Profile: fallback.Profile);
    }

    private RuntimeAccountProfile ResolveCandidateProfile(AgentModelSelection assignment, RuntimeSettingsState state)
    {
        if (assignment.ProfileId is { } profileId)
        {
            var matched = _profiles.FirstOrDefault(item => item.Id == profileId);
            if (matched is not null)
            {
                return matched;
            }
        }

        if (assignment.Runtime is { } runtime)
        {
            var connected = state.AllRuntimes.FirstOrDefault(item => item.Runtime == runtime
                && item.Connection == RuntimeConnection.Connected && item.ProfileId is not null);
            if (connected?.ProfileId is { } connectedId)
            {
                var matched = _profiles.FirstOrDefault(item => item.Id == connectedId);
                if (matched is not null)
                {
                    return matched;
                }
            }

            var first = _profiles.FirstOrDefault(item => item.Runtime == runtime);
            if (first is not null)
            {
                return first;
            }
        }

        return ResolveActiveProfile(state.Preference);
    }

    private void ApplyRefreshedProfileLocked(RuntimeAccountProfile profile, RuntimeSnapshot raw)
    {
        var stamped = StampProfile(raw, profile);
        var previous = _snapshots.GetValueOrDefault(profile.Id, UnknownSnapshot(profile));
        var merged = MergeObservations(previous, ApplyExhaustion(profile.Id, stamped));
        _snapshots[profile.Id] = merged;
        _lastInspectedAt[profile.Id] = _time.GetUtcNow();
        RememberConnectedProfileLocked(profile, merged);
        LogObservation("Refresh", previous, merged);
    }

    internal Task RecordUsageLimitAsync(RuntimeKind runtime, string accountKey, Guid? profileId = null)
    {
        RuntimeSettingsState published;
        lock (_stateLock)
        {
            foreach (var profile in _profiles)
            {
                var matchedById = profileId is { } id && profile.Id == id;
                var matchedByAccount = profile.Runtime == runtime
                    && _snapshots.TryGetValue(profile.Id, out var current)
                    && current.AccountKey == accountKey;
                if ((matchedById || matchedByAccount) && _snapshots.TryGetValue(profile.Id, out var snapshot))
                {
                    var effectiveKey = snapshot.AccountKey ?? accountKey;
                    _exhaustedAccounts.Add((profile.Id, effectiveKey));
                    _snapshots[profile.Id] = snapshot with { Usage = snapshot.Usage with { OrdinaryUsageAllowed = false, }, };
                }
            }

            published = CreateState(_state.Preference, _state.PreferenceError);
        }

        Publish(published);
        return Task.CompletedTask;
    }

    private RuntimeSnapshot ApplyExhaustion(in Guid profileId, RuntimeSnapshot snapshot)
    {
        if (snapshot.AccountKey is not { } account)
        {
            return snapshot;
        }

        var key = (profileId, account);
        if (snapshot.Usage.OrdinaryUsageAllowed is false)
        {
            _exhaustedAccounts.Add(key);
        }
        else if (snapshot.Usage.OrdinaryUsageAllowed is true && snapshot.Usage.BillingObservedAt is { } observed
            && _time.GetUtcNow() - observed < StaleAfter)
        {
            _exhaustedAccounts.Remove(key);
        }
        else if (_exhaustedAccounts.Contains(key))
        {
            return snapshot with { Usage = snapshot.Usage with { OrdinaryUsageAllowed = false, }, };
        }

        return snapshot;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Dispatch rejected for role {Role} (runtime={Runtime}, model={Model}): {Diagnostic}")]
    private partial void LogRoleDispatchRejected(AgentRole role, RuntimeKind runtime, string model, string diagnostic);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Default runtime {FromRuntime} usage exhausted; automatically falling back to connected {ToRuntime}.")]
    private partial void LogRuntimeFallback(RuntimeKind fromRuntime, RuntimeKind toRuntime);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Role {Role} primary runtime {FromRuntime} unavailable; falling back to {ToRuntime} (model={Model}).")]
    private partial void LogRoleFallback(AgentRole role, RuntimeKind fromRuntime, RuntimeKind toRuntime, string model);
}