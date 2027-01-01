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

            if (!isFresh || RuntimeDispatchPolicy.IsSelectionError(state.DispatchDiagnostic))
            {
                state = await EnsureProfileFreshAsync(targetProfile, directory, credentialVariable, cancellationToken,
                    forceInspect: isFresh)
                    .ConfigureAwait(false);
            }

            if (state.CanRunManually && state.Snapshot.AccountKey is not null)
            {
                var activeProfile = ResolveActiveProfileThreadSafe(state.Preference);
                var normalized = RuntimeDispatchPolicy.NormalizePreference(state.Snapshot, state.Preference);
                return (new AgentRunRequest(directory, prompt, normalized, state.Snapshot.AccountKey,
                    true, schema, credentialVariable, activeProfile.ProfileDirectory, Profile: activeProfile), 0);
            }

            if (RuntimeDispatchPolicy.AllowsModel(state.Snapshot, state.Preference) is false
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

        var priority = currentState.Preference.Priority ?? new();
        var ranked = RankCandidates(roleAssignment, currentState, priority, excludedCandidateIndices);
        var compareUsage = priority.Temporary is not null;
        if (compareUsage)
        {
            // Only reset-aware choices need a fresh comparison across profiles.
            var checks = ranked.Select(item => item.Profile).DistinctBy(item => item.Id)
                .Where(profile => !IsProfileDispatchFreshThreadSafe(profile.Id))
                .Select(profile => EnsureProfileFreshAsync(profile, directory, credentialVariable, cancellationToken));
            await Task.WhenAll(checks).ConfigureAwait(false);
            lock (_stateLock)
            {
                currentState = CreateState(_state.Preference, _state.PreferenceError);
            }

            ranked = RankCandidates(roleAssignment, currentState, priority, excludedCandidateIndices);
        }

        var refreshedCatalogs = new HashSet<Guid>();
        var resolved = new List<RoleCandidate>(ranked.Length);
        var diagnostics = new List<string>(ranked.Length);
        foreach (var entry in ranked)
        {
            var candidate = entry;
            var stale = !compareUsage && !IsProfileDispatchFreshThreadSafe(entry.Profile.Id);
            var missingModel = RuntimeDispatchPolicy.IsSelectionError(entry.Check(currentState.PreferenceError, false));
            if (stale || missingModel || refreshedCatalogs.Contains(entry.Profile.Id))
            {
                if (refreshedCatalogs.Add(entry.Profile.Id))
                {
                    currentState = await EnsureProfileFreshAsync(entry.Profile, directory, credentialVariable, cancellationToken,
                        forceInspect: !stale).ConfigureAwait(false);
                }

                var refreshed = currentState.AllRuntimes.FirstOrDefault(item => item.ProfileId == entry.Profile.Id);
                if (refreshed is null)
                {
                    continue;
                }

                candidate = entry with
                {
                    Snapshot = refreshed,
                    Preference = RuntimeDispatchPolicy.NormalizePreference(refreshed, entry.Preference),
                };
            }

            var diagnostic = candidate.Check(currentState.PreferenceError, false);
            if (diagnostic is null)
            {
                return Prepare(candidate, false);
            }

            diagnostics.Add(diagnostic);
            resolved.Add(candidate);
        }

        // A quota preference never promotes a paid attempt or changes the saved overage order.
        foreach (var entry in resolved.OrderBy(item => item.Index))
        {
            if (entry.AllowsCredits && entry.Check(currentState.PreferenceError, true) is null)
            {
                return Prepare(entry, true);
            }
        }

        (AgentRunRequest, int) Prepare(RoleCandidate candidate, bool credits)
        {
            var preference = candidate.Preference with { AllowCreditsOverage = credits, };
            if (candidate.Index != ranked[0].Index)
            {
                LogRoleFallback(roleAssignment.Role, ranked[0].Profile.Runtime, preference.Runtime, preference.ModelId ?? "Default");
            }

            return (new AgentRunRequest(directory, prompt, preference, candidate.Snapshot.AccountKey!,
                true, schema, credentialVariable, candidate.Profile.ProfileDirectory, Profile: candidate.Profile), candidate.Index);
        }

        var firstPreference = resolved.FirstOrDefault()?.Preference ?? currentState.Preference;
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

    private RuntimeAccountProfile? ResolveCandidateProfile(AgentModelSelection assignment, RuntimeSettingsState state)
    {
        if (assignment.ProfileId is { } profileId)
        {
            return _profiles.FirstOrDefault(item => item.Id == profileId);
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

            return _profiles.FirstOrDefault(item => item.Runtime == runtime);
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

    internal Task RecordUsageLimitAsync(RuntimeKind runtime, string accountKey, Guid? profileId = null, string? modelId = null)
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
                    var model = modelId ?? snapshot.Models.FirstOrDefault(item => item.IsDefault)?.Id;
                    var pool = RuntimeUsage.PoolForModel(snapshot.Runtime, model);
                    if (pool != RuntimeQuotaPool.Default && model is not null && snapshot.Usage.HasSeparateGeminiPools())
                    {
                        _limitedPools[(profile.Id, effectiveKey, pool)] = _time.GetUtcNow();
                        _snapshots[profile.Id] = snapshot with
                        {
                            Usage = snapshot.Usage with { LimitedPools = snapshot.Usage.LimitedPools.Append(pool).Distinct().ToArray(), },
                        };
                        continue;
                    }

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

        var key = (ProfileId: profileId, AccountKey: account);
        if (_limitedPools.Count > 0)
        {
            foreach (var limit in _limitedPools.Keys.Where(item => (item.ProfileId, item.AccountKey) == key).ToArray())
            {
                // An inspection already in flight when the run failed cannot confirm recovery.
                var usage = snapshot.Usage;
                if (usage is { State: ObservationState.Current, ObservedAt: { } updated, } && updated > _limitedPools[limit]
                    && updated <= _time.GetUtcNow() && _time.GetUtcNow() - updated < StaleAfter
                    && usage.OrdinaryUsageAllowed is true && usage.HasAvailableWindows(limit.Pool))
                {
                    _limitedPools.Remove(limit);
                    continue;
                }

                snapshot = snapshot with { Usage = usage with { LimitedPools = [.. usage.LimitedPools, limit.Pool,], }, };
            }
        }

        if (snapshot.Usage.OrdinaryUsageAllowed is false)
        {
            _exhaustedAccounts.Add(key);
        }
        else if (snapshot.Usage is { State: ObservationState.Current, OrdinaryUsageAllowed: true, ObservedAt: { } observed, }
            && snapshot.Usage.BillingObservedAt is { } billing && _time.GetUtcNow() - billing < StaleAfter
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