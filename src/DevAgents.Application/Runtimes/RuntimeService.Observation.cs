// -----------------------------------------------------------------------
// <copyright file="RuntimeService.Observation.cs" company="TedToolkit">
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
    private async Task<RuntimeSettingsState> RefreshAsync(
        string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        RuntimeAccountProfile[] profiles;
        lock (_stateLock)
        {
            profiles = _profiles.ToArray();
        }

        try
        {
            var tasks = profiles
                .Select(profile => InspectProfileWithGateAsync(profile, directory, credentialVariable, cancellationToken))
                .ToArray();
            RuntimeSettingsState? latest = null;
            await foreach (var completed in Task.WhenEach(tasks).ConfigureAwait(false))
            {
                var (profile, raw) = await completed.ConfigureAwait(false);
                RuntimeSettingsState published;
                lock (_stateLock)
                {
                    if (_profiles.All(item => item.Id != profile.Id))
                    {
                        continue;
                    }

                    ApplyRefreshedProfileLocked(profile, raw);
                    published = CreateState(_state.Preference, _state.PreferenceError);
                }

                latest = Publish(published);
            }

            if (latest is not null)
            {
                return latest;
            }

            RuntimeSettingsState emptyState;
            lock (_stateLock)
            {
                emptyState = CreateState(_state.Preference, _state.PreferenceError);
            }

            return Publish(emptyState);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Refresh", exception.GetType().Name);
            throw;
        }
    }

    private async Task<RuntimeSettingsState> EnsureProfileFreshAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken,
        bool forceInspect = false)
    {
        var profileGate = GetProfileGate(profile.Id);
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceInspect)
            {
                lock (_stateLock)
                {
                    if (IsProfileDispatchFreshLocked(profile.Id))
                    {
                        return CreateState(_state.Preference, _state.PreferenceError);
                    }
                }
            }

            var raw = await InspectProfileAsync(profile, directory, credentialVariable, cancellationToken)
                .ConfigureAwait(false);
            RuntimeSettingsState published;
            lock (_stateLock)
            {
                ApplyRefreshedProfileLocked(profile, raw);
                published = CreateState(_state.Preference, _state.PreferenceError);
            }

            return Publish(published);
        }
        finally
        {
            profileGate.Release();
        }
    }

    private async Task<(RuntimeAccountProfile Profile, RuntimeSnapshot Snapshot)> InspectProfileWithGateAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        var profileGate = GetProfileGate(profile.Id);
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var raw = await InspectProfileAsync(profile, directory, credentialVariable, cancellationToken).ConfigureAwait(false);
            return (profile, raw);
        }
        finally
        {
            profileGate.Release();
        }
    }

    private async Task<RuntimeSnapshot> InspectProfileAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        var adapter = _runtimes[profile.Runtime];
        int profileCount;
        lock (_stateLock)
        {
            profileCount = _profiles.Count;
        }

        try
        {
            return await adapter.InspectAsync(profile, directory, credentialVariable, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Inspect {profile.Runtime}", exception.GetType().Name);
            if (profileCount == 1)
            {
                throw;
            }

            return UnknownSnapshot(profile) with
            {
                Connection = RuntimeConnection.Failed,
                Diagnostic = $"{DefaultProfileName(profile.Runtime)} inspection failed ({exception.GetType().Name}).",
            };
        }
    }

    private async Task<RuntimeSettingsState> SignInProfileAsync(
        RuntimeAccountProfile profile, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        var adapter = _runtimes[profile.Runtime];
        var profileGate = GetProfileGate(profile.Id);
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var raw = await adapter.SignInAsync(browser, profile.ProfileDirectory, cancellationToken).ConfigureAwait(false);
            RuntimeSettingsState published;
            lock (_stateLock)
            {
                var stamped = StampProfile(raw, profile);
                var previous = _snapshots.GetValueOrDefault(profile.Id, UnknownSnapshot(profile));
                var next = ApplyExhaustion(profile.Id, stamped);
                _snapshots[profile.Id] = next;
                _lastInspectedAt[profile.Id] = _time.GetUtcNow();
                RememberConnectedProfileLocked(profile, next);
                LogObservation("Sign-in", previous, next);
                published = CreateState(_state.Preference, _state.PreferenceError);
            }

            return Publish(published);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Sign-in", exception.GetType().Name);
            throw;
        }
        finally
        {
            profileGate.Release();
        }
    }

    private SemaphoreSlim GetProfileGate(in Guid profileId)
    {
        return _profileInspectGates.GetOrAdd(profileId, static _ => new SemaphoreSlim(1, 1));
    }

    private bool IsProfileDispatchFreshThreadSafe(in Guid profileId)
    {
        lock (_stateLock)
        {
            return IsProfileDispatchFreshLocked(profileId);
        }
    }

    private bool IsProfileDispatchFreshLocked(in Guid profileId)
    {
        if (!_snapshots.TryGetValue(profileId, out var snapshot)
            || snapshot.Connection != RuntimeConnection.Connected
            || snapshot.AccountKey is null
            || Age(snapshot).CatalogState != ObservationState.Current)
        {
            return false;
        }

        return _lastInspectedAt.TryGetValue(profileId, out var inspectedAt)
            && _time.GetUtcNow() - inspectedAt < _dispatchFreshnessTtl;
    }

    private void LogObservation(string operation, RuntimeSnapshot previous, RuntimeSnapshot snapshot)
    {
        var healthy = snapshot.Connection == RuntimeConnection.Connected
            && snapshot.CatalogState == ObservationState.Current && snapshot.Usage.State == ObservationState.Current;
        var changed = previous.Connection != snapshot.Connection
            || previous.CatalogState != snapshot.CatalogState || previous.Usage.State != snapshot.Usage.State;
        var level = changed ? LogLevel.Information : LogLevel.Debug;
        LogRuntimeObservation(healthy ? level : LogLevel.Warning,
            operation, snapshot.Runtime, snapshot.Connection, snapshot.CatalogState, snapshot.Usage.State);
    }

    [LoggerMessage(Message = "Runtime {Runtime} {Operation}: {Connection}. "
        + "catalog: {CatalogState}, usage: {UsageState}.")]
    private partial void LogRuntimeObservation(LogLevel level, string operation, RuntimeKind runtime, RuntimeConnection connection,
        ObservationState catalogState, ObservationState usageState);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Runtime {Operation} could not complete ({ExceptionType}).")]
    private partial void LogRuntimeOperationFailed(string operation, string exceptionType);

    private RuntimeSettingsState CreateState(IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference, string? error)
    {
        if (preference.Priority is { Temporary: { } pin, } priority && pin.ExpiresAt <= _time.GetUtcNow())
        {
            preference = preference with { Priority = priority with { Temporary = null, }, };
        }

        var aged = snapshots.Select(Age).ToArray();
        var active = (preference.SelectedProfileId is { } selectedId
                ? aged.FirstOrDefault(item => item.ProfileId == selectedId)
                : null)
            ?? aged.FirstOrDefault(item => item.Runtime == preference.Runtime)
            ?? aged.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex)
            ?? aged[0];
        var activeProfile = active.ProfileId is { } activeProfileId
            ? _profiles.FirstOrDefault(item => item.Id == activeProfileId)
            : null;
        var manual = RuntimeDispatchPolicy.Evaluate(active, preference, true, error, activeProfile);
        var automatic = RuntimeDispatchPolicy.Evaluate(active, preference, false, error, activeProfile);
        return new(active, preference, manual is null, automatic is null, manual ?? automatic, error, aged);
    }

    private RuntimeSnapshot Age(RuntimeSnapshot snapshot)
    {
        var now = _time.GetUtcNow();
        var staleAfter = StaleAfter;
        var catalog = snapshot.CatalogState == ObservationState.Current && now - snapshot.CatalogObservedAt >= staleAfter
            ? ObservationState.Stale
            : snapshot.CatalogState;
        var usage = snapshot.Usage;
        if (usage.State == ObservationState.Current && now - usage.ObservedAt >= staleAfter)
        {
            usage = usage with { State = ObservationState.Stale, };
        }

        if (usage.BillingObservedAt is not { } billingObservedAt || now - billingObservedAt >= staleAfter)
        {
            usage = usage with { PaidFallbackExcluded = false, };
        }

        return snapshot with { CatalogState = catalog, Usage = usage, };
    }

    private static RuntimeSnapshot MergeObservations(RuntimeSnapshot previous, RuntimeSnapshot current)
    {
        if (current.AccountKey is null || current.AccountKey != previous.AccountKey || current.Runtime != previous.Runtime)
        {
            return current;
        }

        if (current.CatalogState == ObservationState.Unknown && previous.CatalogObservedAt is not null)
        {
            current = current with
            {
                CatalogState = ObservationState.Stale,
                CatalogObservedAt = previous.CatalogObservedAt,
                Models = previous.Models,
            };
        }

        var usage = current.Usage;
        if (usage.State == ObservationState.Unknown && previous.Usage.ObservedAt is not null)
        {
            usage = usage with
            {
                State = ObservationState.Stale,
                ObservedAt = previous.Usage.ObservedAt,
                Windows = previous.Usage.Windows,
                Credits = usage.Credits ?? previous.Usage.Credits,
            };
        }

        return current with { Usage = usage, };
    }

    private RuntimeSnapshot StampProfile(RuntimeSnapshot snapshot, RuntimeAccountProfile profile)
    {
        var isRegistered = !profile.IsDefaultProfile
            || _knownProfiles.ContainsKey(profile.Id)
            || snapshot.Connection == RuntimeConnection.Connected;
        return snapshot with
        {
            ProfileId = profile.Id,
            AccountName = snapshot.AccountName ?? profile.DisplayName,
            IsRegistered = isRegistered,
            BillingMode = profile.BillingMode,
        };
    }

    private static RuntimeSnapshot UnknownSnapshot(RuntimeAccountProfile profile)
    {
        return new(profile.Runtime, RuntimeConnection.Unknown, null, null, ObservationState.Unknown, null, [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false), null, profile.Id,
            profile.DisplayName, !profile.IsDefaultProfile, profile.BillingMode,
            profile.BillingMode == RuntimeBillingMode.UserManaged
                ? RuntimeCapabilities.ExternalAcpDefault
                : RuntimeCapabilities.OfficialSubscriptionDefault);
    }
}