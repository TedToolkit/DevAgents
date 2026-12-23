// -----------------------------------------------------------------------
// <copyright file="RuntimeService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Runtimes;

[Singleton]
public sealed partial class RuntimeService : IRuntimeService, IDisposable
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan _staleAfter = _pollInterval * 2;

    private readonly Dictionary<RuntimeKind, IAgentRuntime> _runtimes;

    private readonly RuntimeKind[] _order;

    private readonly Dictionary<RuntimeKind, RuntimeSnapshot> _snapshots = [];

    private readonly IRuntimePreferenceStore _store;

    private readonly TimeProvider _time;

    private readonly ILogger<RuntimeService> _logger;

    private readonly SemaphoreSlim _gate = new(1);

    private readonly Channel<bool> _refreshRequests = Channel.CreateBounded<bool>(1);

    private readonly HashSet<(RuntimeKind Runtime, string AccountKey)> _exhaustedAccounts = [];

    private RuntimeSettingsState _state;

    private int _disposed;

    public RuntimeService(
        IEnumerable<IAgentRuntime> runtimes, IRuntimePreferenceStore store, TimeProvider time, ILogger<RuntimeService> logger)
    {
        ArgumentNullException.ThrowIfNull(runtimes);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _runtimes = runtimes.ToDictionary(item => item.Kind);
        if (_runtimes.Count == 0)
        {
            throw new ArgumentException("At least one agent runtime is required.", nameof(runtimes));
        }

        _order = _runtimes.Keys.ToArray();
        foreach (var kind in _order)
        {
            _snapshots[kind] = UnknownSnapshot(kind);
        }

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

        _state = CreateState(preference, error);
        foreach (var runtime in _runtimes.Values)
        {
            runtime.CapabilitiesChanged += RuntimeCapabilitiesChanged;
        }
    }

    public event EventHandler<RuntimeStateChangedEventArgs>? Changed;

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

    public async Task<RuntimeSettingsState> RefreshAsync(RuntimeKind runtime, CancellationToken cancellationToken)
    {
        if (!_runtimes.TryGetValue(runtime, out var adapter))
        {
            return State;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await InspectRuntimeAsync(adapter, Environment.CurrentDirectory, null, cancellationToken)
                .ConfigureAwait(false);
            var previous = _snapshots[runtime];
            var merged = MergeObservations(previous, ApplyExhaustion(snapshot));
            _snapshots[runtime] = merged;
            LogObservation("Refresh", previous, merged);
            return Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Refresh {runtime}", exception.GetType().Name);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        return SignInAsync(_state.Preference.Runtime, browser, cancellationToken);
    }

    public async Task<RuntimeSettingsState> SignInAsync(
        RuntimeKind runtime, IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        if (!_runtimes.TryGetValue(runtime, out var adapter))
        {
            throw new InvalidOperationException($"Runtime {runtime} is unavailable.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await adapter.SignInAsync(browser, cancellationToken).ConfigureAwait(false);
            var previous = _snapshots[runtime];
            var next = ApplyExhaustion(snapshot);
            _snapshots[runtime] = next;
            LogObservation("Sign-in", previous, next);
            return Publish(CreateState(_state.Preference, _state.PreferenceError));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed("Sign-in", exception.GetType().Name);
            throw;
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

            try
            {
                _store.Write(preference);
                return Publish(CreateState(preference, null));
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
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            wait.CancelAfter(_pollInterval);
            try
            {
                await _refreshRequests.Reader.ReadAsync(wait.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The poll interval elapsed without a native update.
            }

            await RefreshAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal async Task<AgentRunRequest> PrepareRunAsync(
        string directory, string prompt, JsonElement? schema, string? credentialVariable, CancellationToken cancellationToken)
    {
        var state = await RefreshAsync(directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        if (!state.CanRunManually || state.Snapshot.AccountKey is null)
        {
            throw new InvalidOperationException(state.DispatchDiagnostic ?? "Runtime execution is unavailable.");
        }

        return new AgentRunRequest(directory, prompt, state.Preference, state.Snapshot.AccountKey, true, schema, credentialVariable);
    }

    private async Task<RuntimeSettingsState> RefreshAsync(string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var tasks = _order.Select(kind => InspectRuntimeAsync(_runtimes[kind], directory, credentialVariable, cancellationToken))
                .ToArray();
            var snapshots = await Task.WhenAll(tasks).ConfigureAwait(false);
            foreach (var snapshot in snapshots)
            {
                var previous = _snapshots[snapshot.Runtime];
                var merged = MergeObservations(previous, ApplyExhaustion(snapshot));
                _snapshots[snapshot.Runtime] = merged;
                LogObservation("Refresh", previous, merged);
            }

            return Publish(CreateState(_state.Preference, _state.PreferenceError));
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

    private async Task<RuntimeSnapshot> InspectRuntimeAsync(
        IAgentRuntime runtime, string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        try
        {
            return await runtime.InspectAsync(directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogRuntimeOperationFailed($"Inspect {runtime.Kind}", exception.GetType().Name);
            if (_order.Length == 1)
            {
                throw;
            }

            return UnknownSnapshot(runtime.Kind) with
            {
                Connection = RuntimeConnection.Failed,
                Diagnostic = $"{runtime.Kind} inspection failed ({exception.GetType().Name}).",
            };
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
        return CreateState(_order.Select(kind => _snapshots[kind]).ToArray(), preference, error);
    }

    private RuntimeSettingsState CreateState(IReadOnlyList<RuntimeSnapshot> snapshots, RuntimePreference preference, string? error)
    {
        var aged = snapshots.Select(Age).ToArray();
        var active = aged.FirstOrDefault(item => item.Runtime == preference.Runtime)
            ?? aged.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex)
            ?? aged[0];
        var manual = RuntimeDispatchPolicy.Evaluate(active, preference, true, error);
        var automatic = RuntimeDispatchPolicy.Evaluate(active, preference, false, error);
        return new(active, preference, manual is null, automatic is null, manual ?? automatic, error, aged);
    }

    internal Task RecordUsageLimitAsync(string accountKey)
    {
        return RecordUsageLimitAsync(_state.Preference.Runtime, accountKey);
    }

    internal async Task RecordUsageLimitAsync(RuntimeKind runtime, string accountKey)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _exhaustedAccounts.Add((runtime, accountKey));
            if (_snapshots.TryGetValue(runtime, out var snapshot) && snapshot.AccountKey == accountKey)
            {
                _snapshots[runtime] = snapshot with { Usage = snapshot.Usage with { OrdinaryUsageAllowed = false, }, };
                Publish(CreateState(_state.Preference, _state.PreferenceError));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private RuntimeSnapshot ApplyExhaustion(RuntimeSnapshot snapshot)
    {
        if (snapshot.AccountKey is not { } account)
        {
            return snapshot;
        }

        var key = (snapshot.Runtime, account);
        if (snapshot.Usage.OrdinaryUsageAllowed is false)
        {
            _exhaustedAccounts.Add(key);
        }
        else if (snapshot.Usage.OrdinaryUsageAllowed is true && snapshot.Usage.BillingObservedAt is { } observed
            && _time.GetUtcNow() - observed < _staleAfter)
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
        var catalog = snapshot.CatalogState == ObservationState.Current && now - snapshot.CatalogObservedAt >= _staleAfter
            ? ObservationState.Stale
            : snapshot.CatalogState;
        var usage = snapshot.Usage;
        if (usage.State == ObservationState.Current && now - usage.ObservedAt >= _staleAfter)
        {
            usage = usage with { State = ObservationState.Stale, };
        }

        if (usage.BillingObservedAt is not { } billingObservedAt || now - billingObservedAt >= _staleAfter)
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
            };
        }

        return current with { Usage = usage, };
    }

    private static RuntimeSnapshot UnknownSnapshot(RuntimeKind kind)
    {
        return new(kind, RuntimeConnection.Unknown, false, null, null, ObservationState.Unknown, null, [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false), null);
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

    [Singleton<IRuntimeService>]
    internal static IRuntimeService AsContract(RuntimeService service)
    {
        return service;
    }
}