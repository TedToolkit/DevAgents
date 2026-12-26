// -----------------------------------------------------------------------
// <copyright file="RuntimeService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Runtimes;

[Singleton]
public sealed partial class RuntimeService : IRuntimeService, IDisposable
{
    private readonly Dictionary<RuntimeKind, IAgentRuntime> _runtimes;

    private readonly RuntimeKind[] _order;

    private readonly List<RuntimeAccountProfile> _profiles = [];

    private readonly Dictionary<Guid, RuntimeAccountProfile> _knownProfiles = [];

    private readonly Dictionary<Guid, RuntimeSnapshot> _snapshots = [];

    private readonly IRuntimePreferenceStore _store;

    private readonly TimeProvider _time;

    private readonly ILogger<RuntimeService> _logger;

    private readonly AgentRuntimeOptions _runtimeOptions;

    private readonly SemaphoreSlim _gate = new(1);

    private readonly Channel<bool> _refreshRequests = Channel.CreateBounded<bool>(1);

    private readonly HashSet<(Guid ProfileId, string AccountKey)> _exhaustedAccounts = [];

    private RuntimeSettingsState _state;

    private int _disposed;

    public RuntimeService(
        IEnumerable<IAgentRuntime> runtimes,
        IRuntimePreferenceStore store,
        TimeProvider time,
        ILogger<RuntimeService> logger,
        IOptions<AgentRuntimeOptions>? runtimeOptions = null)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _runtimeOptions = runtimeOptions?.Value ?? new();
        _runtimes = runtimes.ToDictionary(item => item.Kind);
        if (_runtimes.Count == 0)
        {
            throw new ArgumentException("At least one agent runtime is required.", nameof(runtimes));
        }

        _order = _runtimes.Keys.ToArray();
        _store = store;
        _time = time;
        _logger = logger;
        var preference = new RuntimePreference();
        string? error = null;
        try
        {
            preference = store.Read();
        }
        catch (Exception exception) when (IsSettingsFailure(exception))
        {
            LogPreferenceReadFailed(exception.GetType().Name);
            error = "Could not read runtime settings. Select and save a runtime preference to recover.";
        }

        foreach (var known in store.ReadKnownProfiles())
        {
            _knownProfiles[known.Id] = known;
        }

        InitializeProfiles(preference);
        _state = CreateState(preference, error);
        foreach (var runtime in _runtimes.Values)
        {
            runtime.CapabilitiesChanged += RuntimeCapabilitiesChanged;
        }
    }

    public event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    private TimeSpan? PollInterval
    {
        get
        {
            var seconds = Volatile.Read(ref _state)?.Preference.EffectiveUsageRefreshIntervalSeconds
                ?? RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
            return seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
        }
    }

    private TimeSpan StaleAfter
    {
        get
        {
            var seconds = Volatile.Read(ref _state)?.Preference.EffectiveUsageRefreshIntervalSeconds
                ?? RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
            var effective = seconds > 0 ? seconds : RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS;
            return TimeSpan.FromSeconds(effective * (long)_runtimeOptions.UsageStaleMultiplier);
        }
    }

    public RuntimeSettingsState State
    {
        get
        {
            var state = Volatile.Read(ref _state);
            return CreateState(state.AllRuntimes, state.Preference, state.PreferenceError);
        }
    }

    public Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken)
    {
        return RefreshAsync(Environment.CurrentDirectory, null, cancellationToken);
    }

    public async Task<RuntimeSettingsState> RefreshProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profile = _profiles.FirstOrDefault(item => item.Id == profileId);
            if (profile is null)
            {
                return State;
            }

            await InspectProfileLockedAsync(profile, Environment.CurrentDirectory, null, cancellationToken)
                .ConfigureAwait(false);
            return Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Refresh {profileId}", exception.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var runtime = _state.Preference.Runtime;
            var profile = _profiles.FirstOrDefault(item => item.Id == _state.Preference.SelectedProfileId && item.Runtime == runtime)
                ?? _profiles.FirstOrDefault(item => item.Runtime == runtime)
                ?? throw new InvalidOperationException($"Runtime {runtime} is unavailable.");
            return await SignInProfileLockedAsync(profile, browser, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RuntimeSettingsState> AddProfileAsync(
        RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        if (!_runtimes.TryGetValue(runtime, out var adapter))
        {
            throw new InvalidOperationException($"Runtime {runtime} is unavailable.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var defaultUnconnected = _profiles.FirstOrDefault(item =>
                item.Runtime == runtime && item.IsDefaultProfile
                && _snapshots.TryGetValue(item.Id, out var existingSnapshot)
                && existingSnapshot.Connection != RuntimeConnection.Connected);

            RuntimeAccountProfile target;
            var addedNew = false;
            if (defaultUnconnected is not null)
            {
                target = defaultUnconnected;
            }
            else
            {
                var id = Guid.NewGuid();
                var directory = CreateProfileDirectory(id);
                target = new(id, runtime, directory, false);
                addedNew = true;
            }

            var raw = await adapter.SignInAsync(browser, target.ProfileDirectory, cancellationToken).ConfigureAwait(false);
            if (addedNew)
            {
                _profiles.Add(target);
            }

            var stamped = StampProfile(raw, target);
            var previous = _snapshots.GetValueOrDefault(target.Id, UnknownSnapshot(target));
            var next = ApplyExhaustion(target.Id, stamped);
            _snapshots[target.Id] = next;
            RememberConnectedProfileLocked(target, next);
            LogObservation("Add profile", previous, next);

            var updatedPreference = _state.Preference with
            {
                Runtime = next.Connection == RuntimeConnection.Connected ? target.Runtime : _state.Preference.Runtime,
                SelectedProfileId = next.Connection == RuntimeConnection.Connected ? target.Id : _state.Preference.SelectedProfileId,
                Profiles = _profiles.ToArray(),
            };
            TryPersistPreference(updatedPreference);
            return Publish(CreateState(updatedPreference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Add profile", exception.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RuntimeSettingsState> ReconnectProfileAsync(
        Guid profileId, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var profile = _profiles.FirstOrDefault(item => item.Id == profileId)
                ?? throw new InvalidOperationException("The selected AI profile is unavailable.");
            return await SignInProfileLockedAsync(profile, browser, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RuntimeSettingsState> RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var index = _profiles.FindIndex(item => item.Id == profileId);
            if (index < 0)
            {
                return State;
            }

            var removed = _profiles[index];
            _profiles.RemoveAt(index);
            _snapshots.Remove(profileId);
            if (_knownProfiles.Remove(profileId))
            {
                _store.WriteKnownProfiles(_knownProfiles.Values.ToArray());
            }

            DeleteProfileDirectory(removed);

            if (_profiles.All(item => item.Runtime != removed.Runtime) && _runtimes.ContainsKey(removed.Runtime))
            {
                var fallback = CreateDefaultProfile(removed.Runtime);
                _profiles.Add(fallback);
                _snapshots[fallback.Id] = UnknownSnapshot(fallback);
            }

            var nextSelectedId = _state.Preference.SelectedProfileId == profileId
                ? _profiles.FirstOrDefault(item => _snapshots[item.Id].Connection == RuntimeConnection.Connected)?.Id
                    ?? _profiles.FirstOrDefault()?.Id
                : _state.Preference.SelectedProfileId;
            var nextRuntime = _profiles.FirstOrDefault(item => item.Id == nextSelectedId)?.Runtime ?? _state.Preference.Runtime;
            var preference = _state.Preference with
            {
                Runtime = nextRuntime,
                SelectedProfileId = nextSelectedId,
                Profiles = _profiles.ToArray(),
            };
            var writeError = TryPersistPreference(preference);
            return Publish(CreateState(writeError is null ? preference : _state.Preference, writeError));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_runtimes.ContainsKey(preference.Runtime))
            {
                return Publish(CreateState(_state.Preference, "The selected runtime is not available."));
            }

            if (preference.UsageRefreshIntervalSeconds is < 0)
            {
                return Publish(CreateState(_state.Preference,
                    "Usage refresh interval must be 0 or a positive number of seconds."));
            }

            if (preference.AgentExecutionTimeoutMinutes is < 1)
            {
                return Publish(CreateState(_state.Preference,
                    "Agent execution timeout must be at least 1 minute."));
            }

            var intervalChanged = _state.Preference.EffectiveUsageRefreshIntervalSeconds
                != preference.EffectiveUsageRefreshIntervalSeconds;

            var includeProfiles = preference.Profiles is not null
                || preference.SelectedProfileId is not null
                || HasCustomProfiles();
            var normalized = includeProfiles
                ? preference with
                {
                    Profiles = preference.Profiles ?? _profiles.ToArray(),
                    SelectedProfileId = preference.SelectedProfileId ?? ResolveActiveProfile(preference).Id,
                }
                : preference;

            try
            {
                _store.Write(normalized);
                var published = Publish(CreateState(normalized, null));
                if (intervalChanged)
                {
                    _refreshRequests.Writer.TryWrite(true);
                }

                return published;
            }
            catch (Exception exception) when (IsSettingsFailure(exception))
            {
                LogPreferenceWriteFailed(exception.GetType().Name);
                return Publish(CreateState(_state.Preference, "Could not save runtime settings. Retry the selection."));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken).ConfigureAwait(false);
        while (!cancellationToken.IsCancellationRequested)
        {
            if (PollInterval is { } interval)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                wait.CancelAfter(interval);
                try
                {
                    await _refreshRequests.Reader.ReadAsync(wait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    // The poll interval elapsed without a native update.
                }
            }
            else
            {
                await _refreshRequests.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            await RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
    }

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
        var state = await RefreshAsync(directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        if (roleAssignment is null)
        {
            if (state.CanRunManually && state.Snapshot.AccountKey is not null)
            {
                var activeProfile = ResolveActiveProfile(state.Preference);
                return (new AgentRunRequest(directory, prompt, state.Preference, state.Snapshot.AccountKey,
                    true, schema, credentialVariable, activeProfile.ProfileDirectory), 0);
            }

            if (state.Snapshot.Usage.OrdinaryUsageAllowed is false
                && TryFindHealthyFallback(state) is { } fallback)
            {
                LogRuntimeFallback(state.Snapshot.Runtime, fallback.Snapshot.Runtime);
                return (new AgentRunRequest(directory, prompt, fallback.Preference, fallback.Snapshot.AccountKey!,
                    true, schema, credentialVariable, fallback.Profile.ProfileDirectory), 0);
            }

            throw new InvalidOperationException(state.DispatchDiagnostic ?? "Runtime execution is unavailable.");
        }

        if (state.PreferenceError is not null)
        {
            throw new InvalidOperationException(state.PreferenceError);
        }

        var candidates = roleAssignment.ResolveCandidates();
        var primaryRuntime = candidates[0].Runtime ?? ResolveCandidateProfile(candidates[0], state).Runtime;
        var resolved = new List<(int Index, RuntimeAccountProfile Profile,
            RuntimeSnapshot Snapshot, RuntimePreference Preference)>(candidates.Count);
        var diagnostics = new List<string>(candidates.Count);

        for (var i = 0; i < candidates.Count; i++)
        {
            if (excludedCandidateIndices?.Contains(i) == true)
            {
                continue;
            }

            var candidate = candidates[i];
            var targetProfile = ResolveCandidateProfile(candidate, state);
            var snapshot = state.AllRuntimes.FirstOrDefault(item => item.ProfileId == targetProfile.Id)
                ?? state.Snapshot;
            var effectivePreference = state.Preference with
            {
                Runtime = candidate.Runtime ?? targetProfile.Runtime,
                ModelId = candidate.ModelId,
                ReasoningEffort = candidate.ReasoningEffort,
                SelectedProfileId = targetProfile.Id,
            };
            resolved.Add((i, targetProfile, snapshot, effectivePreference));
        }

        // Pass 1: prefer included subscription usage across all candidates before using paid credits overage.
        foreach (var entry in resolved)
        {
            var includedOnly = entry.Preference with { AllowCreditsOverage = false, };
            var diagnostic = RuntimeDispatchPolicy.Evaluate(entry.Snapshot, includedOnly, true, state.PreferenceError);
            if (diagnostic is null && entry.Snapshot.AccountKey is not null)
            {
                if (entry.Index > 0)
                {
                    LogRoleFallback(
                        roleAssignment.Role,
                        primaryRuntime,
                        entry.Preference.Runtime,
                        entry.Preference.ModelId ?? "Default");
                }

                return (new AgentRunRequest(directory, prompt, includedOnly, entry.Snapshot.AccountKey,
                    true, schema, credentialVariable, entry.Profile.ProfileDirectory), entry.Index);
            }

            diagnostics.Add(diagnostic ?? "Runtime execution is unavailable.");
        }

        // Pass 2: allow credits overage if enabled and no candidate has included usage available.
        if (state.Preference.AllowCreditsOverage)
        {
            foreach (var entry in resolved)
            {
                var diagnostic = RuntimeDispatchPolicy.Evaluate(entry.Snapshot, entry.Preference, true, state.PreferenceError);
                if (diagnostic is null && entry.Snapshot.AccountKey is not null)
                {
                    if (entry.Index > 0)
                    {
                        LogRoleFallback(
                            roleAssignment.Role,
                            primaryRuntime,
                            entry.Preference.Runtime,
                            entry.Preference.ModelId ?? "Default");
                    }

                    return (new AgentRunRequest(directory, prompt, entry.Preference, entry.Snapshot.AccountKey,
                        true, schema, credentialVariable, entry.Profile.ProfileDirectory), entry.Index);
                }
            }
        }

        var firstPreference = resolved.FirstOrDefault().Preference ?? state.Preference;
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

    private (RuntimeAccountProfile Profile, RuntimeSnapshot Snapshot, RuntimePreference Preference)? TryFindHealthyFallback(
        RuntimeSettingsState state)
    {
        foreach (var candidate in state.AllRuntimes)
        {
            if (candidate.ProfileId is not { } profileId || candidate.AccountKey is null)
            {
                continue;
            }

            var profile = _profiles.FirstOrDefault(item => item.Id == profileId);
            if (profile is null)
            {
                continue;
            }

            var preference = new RuntimePreference(
                candidate.Runtime,
                SelectedProfileId: profileId,
                AllowCreditsOverage: state.Preference.AllowCreditsOverage);
            if (RuntimeDispatchPolicy.Evaluate(candidate, preference, true, state.PreferenceError) is null)
            {
                return (profile, candidate, preference);
            }
        }

        return null;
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

    private async Task<RuntimeSettingsState> RefreshAsync(
        string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var tasks = _profiles
                .Select(profile => InspectProfileWithKeyAsync(profile, directory, credentialVariable, cancellationToken))
                .ToArray();
            RuntimeSettingsState? latest = null;
            await foreach (var completed in Task.WhenEach(tasks).ConfigureAwait(false))
            {
                var (profile, raw) = await completed.ConfigureAwait(false);
                ApplyRefreshedProfileLocked(profile, raw);
                latest = Publish(CreateState(_state.Preference, _state.PreferenceError));
            }

            return latest ?? Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Refresh", exception.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task InspectProfileLockedAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        var raw = await InspectProfileAsync(profile, directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        ApplyRefreshedProfileLocked(profile, raw);
    }

    private async Task<(RuntimeAccountProfile Profile, RuntimeSnapshot Snapshot)> InspectProfileWithKeyAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        var raw = await InspectProfileAsync(profile, directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        return (profile, raw);
    }

    private void ApplyRefreshedProfileLocked(RuntimeAccountProfile profile, RuntimeSnapshot raw)
    {
        var stamped = StampProfile(raw, profile);
        var previous = _snapshots[profile.Id];
        var merged = MergeObservations(previous, ApplyExhaustion(profile.Id, stamped));
        _snapshots[profile.Id] = merged;
        RememberConnectedProfileLocked(profile, merged);
        LogObservation("Refresh", previous, merged);
    }

    private async Task<RuntimeSnapshot> InspectProfileAsync(
        RuntimeAccountProfile profile, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        var adapter = _runtimes[profile.Runtime];
        try
        {
            return await adapter.InspectAsync(directory, credentialVariable, profile.ProfileDirectory, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Inspect {profile.Runtime}", exception.GetType().Name);
            if (_profiles.Count == 1)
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

    private async Task<RuntimeSettingsState> SignInProfileLockedAsync(
        RuntimeAccountProfile profile, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        var adapter = _runtimes[profile.Runtime];
        try
        {
            var raw = await adapter.SignInAsync(browser, profile.ProfileDirectory, cancellationToken).ConfigureAwait(false);
            var stamped = StampProfile(raw, profile);
            var previous = _snapshots[profile.Id];
            var next = ApplyExhaustion(profile.Id, stamped);
            _snapshots[profile.Id] = next;
            RememberConnectedProfileLocked(profile, next);
            LogObservation("Sign-in", previous, next);
            return Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Sign-in", exception.GetType().Name);
            throw;
        }
    }

    private void InitializeProfiles(RuntimePreference preference)
    {
        if (preference.Profiles is { Count: > 0, } saved)
        {
            foreach (var profile in saved)
            {
                if (_runtimes.ContainsKey(profile.Runtime) && _profiles.All(item => item.Id != profile.Id))
                {
                    _profiles.Add(profile);
                    _snapshots[profile.Id] = SeedInitialSnapshot(profile);
                }
            }
        }

        foreach (var kind in _order)
        {
            if (_profiles.Any(item => item.Runtime == kind))
            {
                continue;
            }

            var profile = CreateDefaultProfile(kind);
            _profiles.Add(profile);
            _snapshots[profile.Id] = SeedInitialSnapshot(profile);
        }
    }

    private RuntimeSnapshot SeedInitialSnapshot(RuntimeAccountProfile profile)
    {
        var hasCached = _knownProfiles.TryGetValue(profile.Id, out var cached);
        return new(
            profile.Runtime,
            RuntimeConnection.Unknown,
            false,
            null,
            cached?.Plan,
            ObservationState.Unknown,
            null,
            [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
            null,
            profile.Id,
            cached?.AccountName,
            hasCached || !profile.IsDefaultProfile);
    }

    private void RememberConnectedProfileLocked(RuntimeAccountProfile profile, RuntimeSnapshot snapshot)
    {
        if (snapshot.Connection != RuntimeConnection.Connected)
        {
            return;
        }

        var next = profile with
        {
            AccountName = snapshot.AccountName ?? profile.AccountName,
            Plan = snapshot.Plan ?? profile.Plan,
        };
        if (_knownProfiles.TryGetValue(profile.Id, out var existing) && existing == next)
        {
            return;
        }

        _knownProfiles[profile.Id] = next;
        _store.WriteKnownProfiles(_knownProfiles.Values.ToArray());
    }

    private RuntimeAccountProfile ResolveActiveProfile(RuntimePreference preference)
    {
        if (preference.SelectedProfileId is { } selectedId
            && _profiles.FirstOrDefault(item => item.Id == selectedId) is { } byId)
        {
            return byId;
        }

        return _profiles.FirstOrDefault(item => item.Runtime == preference.Runtime)
            ?? _profiles.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex)
            ?? _profiles[0];
    }

    private string? TryPersistPreference(RuntimePreference preference)
    {
        try
        {
            _store.Write(preference);
            return null;
        }
        catch (Exception exception) when (IsSettingsFailure(exception))
        {
            LogPreferenceWriteFailed(exception.GetType().Name);
            return "Could not save runtime settings. Retry the selection.";
        }
    }

    private static RuntimeAccountProfile CreateDefaultProfile(RuntimeKind kind)
    {
        return new(DefaultProfileId(kind), kind, null, true);
    }

    private static Guid DefaultProfileId(RuntimeKind kind)
    {
        return kind switch
        {
            RuntimeKind.Codex => new("11111111-1111-1111-1111-111111111111"),
            RuntimeKind.ClaudeCode => new("22222222-2222-2222-2222-222222222222"),
            RuntimeKind.Antigravity => new("33333333-3333-3333-3333-333333333333"),
            RuntimeKind.Gemini => new("44444444-4444-4444-4444-444444444444"),
            _ => Guid.NewGuid(),
        };
    }

    private bool HasCustomProfiles()
    {
        return _profiles.Any(item => !item.IsDefaultProfile);
    }

    private static string DefaultProfileName(RuntimeKind kind)
    {
        return kind switch
        {
            RuntimeKind.ClaudeCode => "Claude Code",
            _ => kind.ToString(),
        };
    }

    private static string CreateProfileDirectory(in Guid id)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevAgents",
            "runtime-profiles",
            id.ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteProfileDirectory(RuntimeAccountProfile profile)
    {
        if (profile.IsDefaultProfile || string.IsNullOrWhiteSpace(profile.ProfileDirectory))
        {
            return;
        }

        try
        {
            var full = Path.GetFullPath(profile.ProfileDirectory);
            if (Directory.Exists(full) && full.Contains("runtime-profiles", StringComparison.OrdinalIgnoreCase))
            {
                Directory.Delete(full, true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup of isolated profile directory.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of isolated profile directory.
        }
    }

    private void RuntimeCapabilitiesChanged(object? sender, EventArgs args)
    {
        _refreshRequests.Writer.TryWrite(true);
    }

    private RuntimeSettingsState Publish(RuntimeSettingsState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke(this, new RuntimeStateChangedEventArgs(state));
        return state;
    }

    private void LogObservation(string operation, RuntimeSnapshot previous, RuntimeSnapshot snapshot)
    {
        var healthy = snapshot.Connection == RuntimeConnection.Connected && snapshot.PassengerAvailable
            && snapshot.CatalogState == ObservationState.Current && snapshot.Usage.State == ObservationState.Current;
        var changed = previous.Connection != snapshot.Connection || previous.PassengerAvailable != snapshot.PassengerAvailable
            || previous.CatalogState != snapshot.CatalogState || previous.Usage.State != snapshot.Usage.State;
        var level = changed ? LogLevel.Information : LogLevel.Debug;
        LogRuntimeObservation(healthy ? level : LogLevel.Warning,
            operation, snapshot.Runtime, snapshot.Connection, snapshot.PassengerAvailable, snapshot.CatalogState, snapshot.Usage.State);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read runtime preferences ({ExceptionType}).")]
    private partial void LogPreferenceReadFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save runtime preferences ({ExceptionType}).")]
    private partial void LogPreferenceWriteFailed(string exceptionType);

    [LoggerMessage(Message = "Runtime {Runtime} {Operation}: {Connection}. Passenger available: {PassengerAvailable}, "
        + "catalog: {CatalogState}, usage: {UsageState}.")]
    private partial void LogRuntimeObservation(LogLevel level, string operation, RuntimeKind runtime, RuntimeConnection connection,
        bool passengerAvailable, ObservationState catalogState, ObservationState usageState);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Runtime {Operation} could not complete ({ExceptionType}).")]
    private partial void LogRuntimeOperationFailed(string operation, string exceptionType);

    private RuntimeSettingsState CreateState(RuntimePreference preference, string? error)
    {
        return CreateState(_profiles.Select(profile => _snapshots[profile.Id]).ToArray(), preference, error);
    }

    private RuntimeSettingsState CreateState(IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference, string? error)
    {
        var aged = snapshots.Select(Age).ToArray();
        var active = (preference.SelectedProfileId is { } selectedId
                ? aged.FirstOrDefault(item => item.ProfileId == selectedId)
                : null)
            ?? aged.FirstOrDefault(item => item.Runtime == preference.Runtime)
            ?? aged.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex)
            ?? aged[0];
        var manual = RuntimeDispatchPolicy.Evaluate(active, preference, true, error);
        var automatic = RuntimeDispatchPolicy.Evaluate(active, preference, false, error);
        return new(active, preference, manual is null, automatic is null, manual ?? automatic, error, aged);
    }

    internal async Task RecordUsageLimitAsync(RuntimeKind runtime, string accountKey, Guid? profileId = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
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

            Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        finally
        {
            _gate.Release();
        }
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
            IsRegistered = isRegistered,
        };
    }

    private static RuntimeSnapshot UnknownSnapshot(RuntimeAccountProfile profile)
    {
        return new(profile.Runtime, RuntimeConnection.Unknown, false, null, null, ObservationState.Unknown, null, [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false), null, profile.Id);
    }

    private static bool IsSettingsFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var runtime in _runtimes.Values)
        {
            runtime.CapabilitiesChanged -= RuntimeCapabilitiesChanged;
        }

        _gate.Dispose();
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

    [Singleton<IRuntimeService>]
    internal static IRuntimeService AsContract(RuntimeService service)
    {
        return service;
    }
}