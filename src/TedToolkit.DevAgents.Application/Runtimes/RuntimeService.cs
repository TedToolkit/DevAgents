// -----------------------------------------------------------------------
// <copyright file="RuntimeService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;

namespace TedToolkit.DevAgents.Application.Runtimes;

[Singleton]
public sealed partial class RuntimeService : IRuntimeService, IDisposable
{
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan _staleAfter = _pollInterval * 2;

    private readonly IAgentRuntime _runtime;

    private readonly IRuntimePreferenceStore _store;

    private readonly TimeProvider _time;

    private readonly ILogger<RuntimeService> _logger;

    private readonly SemaphoreSlim _gate = new(1);

    private readonly Channel<bool> _refreshRequests = Channel.CreateBounded<bool>(1);

    private readonly HashSet<string> _exhaustedAccounts = new(StringComparer.Ordinal);

    private RuntimeSettingsState _state;

    private int _disposed;

    public RuntimeService(IAgentRuntime runtime, IRuntimePreferenceStore store, TimeProvider time, ILogger<RuntimeService> logger)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _runtime = runtime;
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

        _state = CreateState(UnknownSnapshot(runtime.Kind), preference, error);
        _runtime.CapabilitiesChanged += RuntimeCapabilitiesChanged;
    }

    public event EventHandler<RuntimeStateChangedEventArgs>? Changed;

    public RuntimeSettingsState State
    {
        get
        {
            var state = Volatile.Read(ref _state);
            return CreateState(state.Snapshot, state.Preference, state.PreferenceError);
        }
    }

    public Task<RuntimeSettingsState> RefreshAsync(CancellationToken cancellationToken)
    {
        return RefreshAsync(Environment.CurrentDirectory, null, cancellationToken);
    }

    public async Task<RuntimeSettingsState> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await _runtime.SignInAsync(browser, cancellationToken).ConfigureAwait(false);
            LogObservation("Sign-in", snapshot);
            return Publish(CreateState(ApplyExhaustion(snapshot), _state.Preference, _state.PreferenceError));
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
            if (preference.Runtime != _runtime.Kind)
            {
                return Publish(CreateState(_state.Snapshot, _state.Preference, "The selected runtime is not available."));
            }

            try
            {
                _store.Write(preference);
                return Publish(CreateState(_state.Snapshot, preference, null));
            }
            catch (Exception exception) when (IsSettingsFailure(exception))
            {
                LogPreferenceWriteFailed(exception.GetType().Name);
                return Publish(CreateState(_state.Snapshot, _state.Preference, "Could not save runtime settings. Retry the selection."));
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
        string directory, string prompt, JsonElement? schema, string? credentialVariable, CancellationToken cancellationToken,
        bool isInteractive = true)
    {
        var state = await RefreshAsync(directory, credentialVariable, cancellationToken).ConfigureAwait(false);
        if (!(isInteractive ? state.CanRunManually : state.CanRunAutomatically) || state.Snapshot.AccountKey is null)
        {
            throw new InvalidOperationException(RuntimeDispatchPolicy.Evaluate(state.Snapshot, state.Preference, isInteractive,
                state.PreferenceError) ?? "Runtime execution is unavailable.");
        }

        return new AgentRunRequest(directory, prompt, state.Preference, state.Snapshot.AccountKey, isInteractive, schema,
            credentialVariable);
    }

    private async Task<RuntimeSettingsState> RefreshAsync(string directory, string? credentialVariable, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await _runtime.InspectAsync(directory, credentialVariable, cancellationToken).ConfigureAwait(false);
            var merged = MergeObservations(_state.Snapshot, ApplyExhaustion(snapshot));
            LogObservation("Refresh", merged);
            return Publish(CreateState(merged, _state.Preference, _state.PreferenceError));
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

    private void LogObservation(string operation, RuntimeSnapshot snapshot)
    {
        var previous = _state.Snapshot;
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

    private RuntimeSettingsState CreateState(RuntimeSnapshot snapshot, RuntimePreference preference, string? error)
    {
        snapshot = Age(snapshot);
        var manual = RuntimeDispatchPolicy.Evaluate(snapshot, preference, true, error);
        var automatic = RuntimeDispatchPolicy.Evaluate(snapshot, preference, false, error);
        return new(snapshot, preference, manual is null, automatic is null, manual ?? automatic, error);
    }

    internal async Task RecordUsageLimitAsync(string accountKey)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            _exhaustedAccounts.Add(accountKey);
            var snapshot = _state.Snapshot;
            if (snapshot.AccountKey == accountKey)
            {
                snapshot = snapshot with { Usage = snapshot.Usage with { OrdinaryUsageAllowed = false, }, };
                Publish(CreateState(snapshot, _state.Preference, _state.PreferenceError));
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

        if (snapshot.Usage.OrdinaryUsageAllowed is false)
        {
            _exhaustedAccounts.Add(account);
        }
        else if (snapshot.Usage.OrdinaryUsageAllowed is true && snapshot.Usage.BillingObservedAt is { } observed
            && _time.GetUtcNow() - observed < _staleAfter)
        {
            _exhaustedAccounts.Remove(account);
        }
        else if (_exhaustedAccounts.Contains(account))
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

        _runtime.CapabilitiesChanged -= RuntimeCapabilitiesChanged;
        _gate.Dispose();
    }

    [Singleton<IRuntimeService>]
    internal static IRuntimeService AsContract(RuntimeService service)
    {
        return service;
    }
}