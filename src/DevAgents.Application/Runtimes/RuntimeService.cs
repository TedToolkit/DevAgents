// -----------------------------------------------------------------------
// <copyright file="RuntimeService.cs" company="TedToolkit">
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

[Singleton]
public sealed partial class RuntimeService : IRuntimeService, IDisposable
{
    private static readonly TimeSpan _dispatchFreshnessTtl = TimeSpan.FromSeconds(30);

    private readonly Dictionary<RuntimeKind, IAgentRuntime> _runtimes;

    private readonly RuntimeKind[] _order;

    private readonly List<RuntimeAccountProfile> _profiles = [];

    private readonly Dictionary<Guid, RuntimeAccountProfile> _knownProfiles = [];

    private readonly Dictionary<Guid, RuntimeSnapshot> _snapshots = [];

    private readonly Dictionary<Guid, DateTimeOffset> _lastInspectedAt = [];

    private readonly IRuntimePreferenceStore _store;

    private readonly TimeProvider _time;

    private readonly ILogger<RuntimeService> _logger;

    private readonly AgentRuntimeOptions _runtimeOptions;

    private readonly Lock _stateLock = new();

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _profileInspectGates = [];

    private readonly Channel<bool> _refreshRequests = Channel.CreateBounded<bool>(1);

    private readonly HashSet<(Guid ProfileId, string AccountKey)> _exhaustedAccounts = [];

    private readonly Dictionary<(Guid ProfileId, string AccountKey, RuntimeQuotaPool Pool), DateTimeOffset> _limitedPools = [];

    private readonly ITimer _priorityTimer;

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
        _priorityTimer = time.CreateTimer(_ => NotifyPriorityExpiry(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        SchedulePriorityExpiry(_state.Preference);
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
        RuntimeAccountProfile? profile;
        lock (_stateLock)
        {
            profile = _profiles.FirstOrDefault(item => item.Id == profileId);
        }

        if (profile is null)
        {
            return State;
        }

        try
        {
            return await EnsureProfileFreshAsync(profile, Environment.CurrentDirectory, null, cancellationToken, forceInspect: true)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Refresh {profileId}", exception.GetType().Name);
            throw;
        }
    }

    public Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        RuntimeAccountProfile profile;
        lock (_stateLock)
        {
            var runtime = _state.Preference.Runtime;
            profile = _profiles.FirstOrDefault(item => item.Id == _state.Preference.SelectedProfileId && item.Runtime == runtime)
                ?? _profiles.FirstOrDefault(item => item.Runtime == runtime)
                ?? throw new InvalidOperationException($"Runtime {runtime} is unavailable.");
        }

        return SignInProfileAsync(profile, browser, cancellationToken);
    }

    public async Task<RuntimeSettingsState> AddProfileAsync(
        RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        if (!_runtimes.TryGetValue(runtime, out var adapter))
        {
            throw new InvalidOperationException($"Runtime {runtime} is unavailable.");
        }

        RuntimeAccountProfile target;
        var addedNew = false;
        lock (_stateLock)
        {
            var defaultUnconnected = _profiles.FirstOrDefault(item =>
                item.Runtime == runtime && item.IsDefaultProfile
                && _snapshots.TryGetValue(item.Id, out var existingSnapshot)
                && existingSnapshot.Connection != RuntimeConnection.Connected);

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
        }

        var profileGate = GetProfileGate(target.Id);
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var raw = await adapter.SignInAsync(browser, target.ProfileDirectory, cancellationToken).ConfigureAwait(false);
            RuntimeSettingsState published;
            lock (_stateLock)
            {
                if (addedNew && _profiles.All(item => item.Id != target.Id))
                {
                    _profiles.Add(target);
                }

                var stamped = StampProfile(raw, target);
                var previous = _snapshots.GetValueOrDefault(target.Id, UnknownSnapshot(target));
                var next = ApplyExhaustion(target.Id, stamped);
                _snapshots[target.Id] = next;
                _lastInspectedAt[target.Id] = _time.GetUtcNow();
                RememberConnectedProfileLocked(target, next);
                LogObservation("Add profile", previous, next);

                var updatedPreference = _state.Preference with
                {
                    Runtime = next.Connection == RuntimeConnection.Connected ? target.Runtime : _state.Preference.Runtime,
                    SelectedProfileId = next.Connection == RuntimeConnection.Connected ? target.Id : _state.Preference.SelectedProfileId,
                    Profiles = _profiles.ToArray(),
                };
                TryPersistPreference(updatedPreference);
                published = CreateState(updatedPreference, _state.PreferenceError);
            }

            return Publish(published);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Add profile", exception.GetType().Name);
            throw;
        }
        finally
        {
            profileGate.Release();
        }
    }

    public Task<RuntimeSettingsState> ReconnectProfileAsync(
        Guid profileId, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        RuntimeAccountProfile profile;
        lock (_stateLock)
        {
            profile = _profiles.FirstOrDefault(item => item.Id == profileId)
                ?? throw new InvalidOperationException("The selected AI profile is unavailable.");
        }

        return SignInProfileAsync(profile, browser, cancellationToken);
    }

    public Task<RuntimeSettingsState> RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RuntimeSettingsState? published = null;
        lock (_stateLock)
        {
            var index = _profiles.FindIndex(item => item.Id == profileId);
            if (index < 0)
            {
                return Task.FromResult(State);
            }

            var removed = _profiles[index];
            _profiles.RemoveAt(index);
            _snapshots.Remove(profileId);
            _lastInspectedAt.Remove(profileId);
            if (_knownProfiles.Remove(profileId))
            {
                _store.WriteKnownProfiles(_knownProfiles.Values.ToArray());
            }

            DeleteProfileDirectory(removed);

            if (_profiles.All(item => item.Runtime != removed.Runtime)
                && removed.Runtime != RuntimeKind.Acp
                && _runtimes.ContainsKey(removed.Runtime))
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
                Priority = _state.Preference.Priority is { Temporary: { } pin, } priority && pin.ProfileId == profileId
                    ? priority with { Temporary = null, }
                    : _state.Preference.Priority,
                Runtime = nextRuntime,
                SelectedProfileId = nextSelectedId,
                Profiles = _profiles.ToArray(),
            };
            var writeError = TryPersistPreference(preference);
            published = CreateState(writeError is null ? preference : _state.Preference, writeError);
        }

        return Task.FromResult(Publish(published));
    }

    public async Task<RuntimeSettingsState> SaveExternalProfileAsync(
        RuntimeAccountProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        cancellationToken.ThrowIfCancellationRequested();
        if (profile.Runtime != RuntimeKind.Acp)
        {
            throw new ArgumentException("Only ACP external runtime profiles can be saved via this operation.", nameof(profile));
        }

        if (!_runtimes.ContainsKey(RuntimeKind.Acp))
        {
            throw new InvalidOperationException("ACP runtime is unavailable.");
        }

        if (string.IsNullOrWhiteSpace(profile.DisplayName))
        {
            throw new ArgumentException("A display name is required for an external ACP runtime.", nameof(profile));
        }

        if (string.IsNullOrWhiteSpace(profile.Executable))
        {
            throw new ArgumentException("An executable command is required for an external ACP runtime.", nameof(profile));
        }

        if (profile.BillingMode != RuntimeBillingMode.UserManaged || !profile.UserManagedBillingAcknowledged)
        {
            throw new InvalidOperationException(
                "User-managed external runtime requires explicit billing and authentication acknowledgment.");
        }

        var normalizedId = profile.Id == Guid.Empty ? Guid.NewGuid() : profile.Id;
        var normalized = profile with
        {
            Id = normalizedId,
            IsDefaultProfile = false,
            DisplayName = profile.DisplayName.Trim(),
            AccountName = profile.DisplayName.Trim(),
            Executable = profile.Executable.Trim(),
            Arguments = profile.Arguments
                ?.Where(arg => !string.IsNullOrWhiteSpace(arg))
                .Select(arg => arg.Trim())
                .ToArray() ?? Array.Empty<string>(),
        };

        var profileGate = GetProfileGate(normalized.Id);
        await profileGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RuntimeSettingsState savedState;
            lock (_stateLock)
            {
                var existingIndex = _profiles.FindIndex(item => item.Id == normalized.Id);
                if (existingIndex >= 0)
                {
                    _profiles[existingIndex] = normalized;
                }
                else
                {
                    _profiles.Add(normalized);
                }

                _snapshots[normalized.Id] = UnknownSnapshot(normalized);
                var updatedPreference = _state.Preference with
                {
                    Runtime = normalized.Runtime,
                    SelectedProfileId = normalized.Id,
                    Profiles = _profiles.ToArray(),
                };
                var writeError = TryPersistPreference(updatedPreference);
                savedState = CreateState(writeError is null ? updatedPreference : _state.Preference, writeError);
            }

            Publish(savedState);

            var raw = await InspectProfileAsync(normalized, Environment.CurrentDirectory, null, cancellationToken)
                .ConfigureAwait(false);
            RuntimeSettingsState published;
            lock (_stateLock)
            {
                if (_profiles.All(item => item.Id != normalized.Id))
                {
                    return State;
                }

                ApplyRefreshedProfileLocked(normalized, raw);
                published = CreateState(_state.Preference, _state.PreferenceError);
            }

            return Publish(published);
        }
        finally
        {
            profileGate.Release();
        }
    }

    public Task<RuntimeSettingsState> SetProfileCreditsOverageAsync(
        Guid profileId, bool allowCreditsOverage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RuntimeSettingsState published;
        lock (_stateLock)
        {
            var index = _profiles.FindIndex(item => item.Id == profileId);
            if (index < 0)
            {
                return Task.FromResult(State);
            }

            _profiles[index] = _profiles[index] with { AllowCreditsOverage = allowCreditsOverage, };
            var isSelected = _state.Preference.SelectedProfileId == profileId;
            var preference = _state.Preference with
            {
                AllowCreditsOverage = isSelected ? allowCreditsOverage : _state.Preference.AllowCreditsOverage,
                Profiles = _profiles.ToArray(),
            };
            var writeError = TryPersistPreference(preference);
            published = CreateState(writeError is null ? preference : _state.Preference, writeError);
        }

        return Task.FromResult(Publish(published));
    }

    public Task<RuntimeSettingsState> SetPreferenceAsync(RuntimePreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        cancellationToken.ThrowIfCancellationRequested();
        RuntimeSettingsState published;
        var triggerRefresh = false;
        lock (_stateLock)
        {
            if (!_runtimes.ContainsKey(preference.Runtime))
            {
                published = CreateState(_state.Preference, "The selected runtime is not available.");
            }
            else if (preference.UsageRefreshIntervalSeconds is < 0)
            {
                published = CreateState(_state.Preference,
                    "Usage refresh interval must be 0 or a positive number of seconds.");
            }
            else if (preference.Priority?.PreferredProvider is { } preferred && !Enum.IsDefined(preferred))
            {
                published = CreateState(_state.Preference, "The preferred provider is not valid.");
            }
            else if (preference.MaxConcurrentAgents is < 1)
            {
                published = CreateState(_state.Preference,
                    "Maximum concurrent Agents must be at least 1.");
            }
            else if (preference.MaxConcurrentTasks is < 1)
            {
                published = CreateState(_state.Preference,
                    "Maximum concurrent Tasks must be at least 1.");
            }
            else if (preference.MaxConcurrentReviews is < 1)
            {
                published = CreateState(_state.Preference,
                    "Maximum concurrent Reviews must be at least 1.");
            }
            else
            {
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
                    published = CreateState(normalized, null);
                    triggerRefresh = intervalChanged;
                }
                catch (Exception exception) when (IsSettingsFailure(exception))
                {
                    LogPreferenceWriteFailed(exception.GetType().Name);
                    published = CreateState(_state.Preference, "Could not save runtime settings. Retry the selection.");
                }
            }
        }

        var result = Publish(published);
        SchedulePriorityExpiry(result.Preference);
        if (triggerRefresh)
        {
            _refreshRequests.Writer.TryWrite(true);
        }

        return Task.FromResult(result);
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

    private async Task<(RuntimeAccountProfile Profile, RuntimeSnapshot Snapshot, RuntimePreference Preference)?>
        TryFindHealthyFallbackAsync(
        RuntimeSettingsState state, string directory, string? credentialVariable, Guid? excludeProfileId,
        CancellationToken cancellationToken)
    {
        RuntimeAccountProfile[] candidates;
        lock (_stateLock)
        {
            var excluded = excludeProfileId is { } id
                ? _profiles.FirstOrDefault(item => item.Id == id)
                : null;
            var sourceBillingMode = excluded?.BillingMode ?? RuntimeBillingMode.SubscriptionManaged;
            candidates = _profiles
                .Where(item => item.Id != excludeProfileId
                    && (sourceBillingMode == RuntimeBillingMode.UserManaged
                        || item.BillingMode == RuntimeBillingMode.SubscriptionManaged))
                .ToArray();
        }

        foreach (var profile in candidates)
        {
            var candidate = state.AllRuntimes.FirstOrDefault(item => item.ProfileId == profile.Id);
            var needsProbe = candidate is null
                || candidate.Connection == RuntimeConnection.Unknown
                || candidate.CatalogState != ObservationState.Current
                || !IsProfileDispatchFreshThreadSafe(profile.Id);
            if (needsProbe)
            {
                try
                {
                    state = await EnsureProfileFreshAsync(profile, directory, credentialVariable, cancellationToken)
                        .ConfigureAwait(false);
                    candidate = state.AllRuntimes.FirstOrDefault(item => item.ProfileId == profile.Id);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    continue;
                }
            }

            if (candidate is null || candidate.AccountKey is null)
            {
                continue;
            }

            var preference = new RuntimePreference(
                candidate.Runtime,
                SelectedProfileId: profile.Id,
                AllowCreditsOverage: profile.AllowCreditsOverage ?? state.Preference.AllowCreditsOverage);
            if (RuntimeDispatchPolicy.Evaluate(candidate, preference, true, state.PreferenceError, profile) is null)
            {
                return (profile, candidate, preference);
            }
        }

        return null;
    }

    private RuntimeAccountProfile ResolveActiveProfileThreadSafe(RuntimePreference preference)
    {
        lock (_stateLock)
        {
            return ResolveActiveProfile(preference);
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
            if (kind == RuntimeKind.Acp || _profiles.Any(item => item.Runtime == kind))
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
            null,
            cached?.Plan,
            ObservationState.Unknown,
            null,
            [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
            null,
            profile.Id,
            cached?.AccountName ?? profile.DisplayName,
            hasCached || !profile.IsDefaultProfile,
            profile.BillingMode,
            profile.BillingMode == RuntimeBillingMode.UserManaged
                ? RuntimeCapabilities.ExternalAcpDefault
                : RuntimeCapabilities.OfficialSubscriptionDefault);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read runtime preferences ({ExceptionType}).")]
    private partial void LogPreferenceReadFailed(string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save runtime preferences ({ExceptionType}).")]
    private partial void LogPreferenceWriteFailed(string exceptionType);

    private RuntimeSettingsState CreateState(RuntimePreference preference, string? error)
    {
        return CreateState(_profiles.Select(profile => _snapshots[profile.Id]).ToArray(), preference, error);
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

        _priorityTimer.Dispose();
        foreach (var gate in _profileInspectGates.Values)
        {
            gate.Dispose();
        }

        _profileInspectGates.Clear();
    }

    [Singleton<IRuntimeService>]
    internal static IRuntimeService AsContract(RuntimeService service)
    {
        return service;
    }
}