// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Updates;

[Singleton]
public sealed partial class ApplicationUpdateService : IApplicationUpdateService, IDisposable
{
    private readonly UpdateFeedOptions _options;

    private readonly IUpdatePreferenceStore _preferences;

    private readonly IUpdateStateStore _stateStore;

    private readonly IReleaseFeedClient _feedClient;

    private readonly IApplicationUpdater _updater;

    private readonly TimeProvider _time;

    private readonly ILogger<ApplicationUpdateService> _logger;

    private readonly SemaphoreSlim _operationGate = new(1, 1);

    private ApplicationUpdateState _state;

    private UpdatePersistedState _persistedState;

    private CancellationTokenSource? _downloadCancellation;

    private IReadOnlyList<GitHubReleaseAssetRecord>? _availableAssets;

    private int _disposed;

    public ApplicationUpdateService(
        UpdateFeedOptions options,
        IUpdatePreferenceStore preferences,
        IUpdateStateStore stateStore,
        IReleaseFeedClient feedClient,
        IApplicationUpdater updater,
        TimeProvider time,
        ILogger<ApplicationUpdateService> logger)
    {
        _options = options;
        _preferences = preferences;
        _stateStore = stateStore;
        _feedClient = feedClient;
        _updater = updater;
        _time = time;
        _logger = logger;

        var preference = ReadPreferenceSafe();
        _persistedState = ReadPersistedStateSafe();

        var (statusMessage, failureMessage) = ProcessPreviousInstall();
        if (!preference.CheckForUpdates)
        {
            _ = DiscardQuietlyAsync();
        }

        _state = new(
            _options.CurrentVersion,
            _updater.CanSelfUpdate,
            _updater.InstalledLocation,
            _updater.ManualUpdateReason,
            _options.ReleasesPageUri,
            preference,
            ApplicationUpdateStage.Idle,
            null,
            0,
            statusMessage,
            failureMessage,
            null);
    }

    public event EventHandler<ApplicationUpdateStateChangedEventArgs>? Changed;

    public event EventHandler? RestartShutdownRequested;

    public ApplicationUpdateState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    [Singleton<IApplicationUpdateService>]
    internal static IApplicationUpdateService AsContract(ApplicationUpdateService service)
    {
        return service;
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        if (State.Preference.CheckForUpdates)
        {
            await CheckIfDueAsync(cancellationToken).ConfigureAwait(false);
        }

        using var timer = new PeriodicTimer(_options.EffectiveMonitorPollInterval, _time);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (State.Preference.CheckForUpdates)
            {
                await CheckIfDueAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task<ApplicationUpdateState> CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CheckForUpdatesCoreAsync(userInitiated, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<ApplicationUpdateState> DownloadAvailableUpdateAsync(CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = State;
            if (!_updater.CanSelfUpdate || current.Stage is ApplicationUpdateStage.Ready or ApplicationUpdateStage.Restarting)
            {
                return current;
            }

            if (current.AvailableRelease is null || _availableAssets is not { Count: > 0, })
            {
                current = await CheckForUpdatesCoreAsync(true, cancellationToken).ConfigureAwait(false);
            }

            if (current.Stage is not (ApplicationUpdateStage.Available or ApplicationUpdateStage.Failed)
                || current.AvailableRelease is not { } release || _availableAssets is not { Count: > 0, } assets)
            {
                return current;
            }

            return await DownloadAndStageAsync(release, assets, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<ApplicationUpdateActionResult> RequestRestartToUpdateAsync(CancellationToken cancellationToken)
    {
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = State;
            if (current.Stage == ApplicationUpdateStage.Restarting)
            {
                return new(true, false, "Restarting to install update.");
            }

            var machine = new ApplicationUpdateMachine(current.Stage);
            if (!_updater.CanSelfUpdate || current.AvailableRelease is not { } ready
                || !(await machine.TryRestartAsync().ConfigureAwait(false)).Succeeded)
            {
                return new(false, false, "No downloaded update is ready to install.");
            }

            RecordInstall(ready);
            Publish(current with
            {
                Stage = machine.State,
                FailureMessage = null,
                StatusMessage = $"Restarting to install DevAgents {ready.Version}...",
            });
            LogRestartingToInstall(ready.Version);
            RestartShutdownRequested?.Invoke(this, EventArgs.Empty);
            return new(true, true, State.StatusMessage);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    public async Task<ApplicationUpdateState> SetPreferenceAsync(
        ApplicationUpdatePreference preference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preference);
        if (!Enum.IsDefined(preference.Channel))
        {
            throw new ArgumentException("Unknown update channel.", nameof(preference));
        }

        bool triggerCheck;
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var current = State;
            _preferences.Write(preference);
            var channelChanged = current.Preference.Channel != preference.Channel;
            var next = current with { Preference = preference, FailureMessage = null, };
            var reset = current.Stage != ApplicationUpdateStage.Restarting && (!preference.CheckForUpdates || channelChanged);
            if (reset)
            {
                var machine = new ApplicationUpdateMachine(current.Stage);
                await machine.ResetAsync().ConfigureAwait(false);
                next = next with
                {
                    Stage = machine.State,
                    AvailableRelease = null,
                    DownloadProgressPercent = 0,
                    StatusMessage = null,
                };
            }

            Publish(next);
            if (reset)
            {
                await DiscardAsync().ConfigureAwait(false);
            }

            triggerCheck = preference.CheckForUpdates && (channelChanged || !current.Preference.CheckForUpdates);
        }
        finally
        {
            _operationGate.Release();
        }

        if (triggerCheck)
        {
            return await CheckForUpdatesAsync(false, cancellationToken).ConfigureAwait(false);
        }

        return State;
    }

    public void PrepareForWindowClose()
    {
        if (StagedRelease(State) is not { } ready)
        {
            return;
        }

        RecordInstall(ready);
    }

    private void RecordInstall(AvailableReleaseInfo ready)
    {
        SavePersistedState(_persistedState with { InstallingVersion = ready.Version, NotInstalledReason = null, });
    }

    public void InstallPendingOnExit()
    {
        var current = State;
        if (StagedRelease(current) is null)
        {
            return;
        }

        _updater.Install(current.Stage == ApplicationUpdateStage.Restarting, reason => _stateStore.RecordNotInstalled(reason));
    }

    /// <summary>Gets the release tied to the verified package in this snapshot.</summary>
    private static AvailableReleaseInfo? StagedRelease(ApplicationUpdateState current)
    {
        return current.CanSelfUpdate && current.Stage is ApplicationUpdateStage.Ready or ApplicationUpdateStage.Restarting
            ? current.AvailableRelease
            : null;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _downloadCancellation?.Cancel();
        _downloadCancellation?.Dispose();
        _operationGate.Dispose();
    }

    private async Task CheckIfDueAsync(CancellationToken cancellationToken)
    {
        if (State.LastCheckedAt is { } lastChecked && (_time.GetUtcNow() - lastChecked) < _options.EffectiveCheckInterval)
        {
            return;
        }

        try
        {
            await CheckForUpdatesAsync(false, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown in progress.
        }
    }

    private async Task<ApplicationUpdateState> CheckForUpdatesCoreAsync(
        bool userInitiated, CancellationToken cancellationToken)
    {
        var current = State;
        var machine = new ApplicationUpdateMachine(current.Stage);
        if (!(await machine.TryCheckAsync().ConfigureAwait(false)).Succeeded)
        {
            return current;
        }

        Publish(current with
        {
            Stage = machine.State,
            FailureMessage = null,
            StatusMessage = "Checking for updates...",
        });

        ReleaseSelectionResult? selection = null;
        string? failure;
        try
        {
            var feed = await _feedClient.ListReleasesAsync(_options.ReleasesApiUri, cancellationToken).ConfigureAwait(false);
            failure = feed.FailureReason;
            if (feed.Found)
            {
                selection = ReleaseAssetSelector.Evaluate(feed.Releases, _options.CurrentVersion, current.Preference.Channel,
                    _options.ReleasesPageUri, ReleaseAssetSelector.ThisSystemsAsset());
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or TimeoutException)
        {
            failure = exception.Message;
        }
        catch
        {
            Publish(current);
            throw;
        }

        var staged = StagedRelease(current);
        if (selection is null)
        {
            LogCheckFailed(failure ?? "Unknown error");
            if (staged is not null)
            {
                // A failed recheck has no new release and cannot invalidate an already verified package.
                return Publish(current with { FailureMessage = userInitiated ? failure : null, });
            }

            if (userInitiated || current.AvailableRelease is not null)
            {
                await machine.CheckFailedAsync().ConfigureAwait(false);
            }
            else
            {
                await machine.ResetAsync().ConfigureAwait(false);
            }

            return Publish(current with
            {
                Stage = machine.State,
                FailureMessage = userInitiated ? failure : null,
                StatusMessage = null,
            });
        }

        var now = _time.GetUtcNow();
        if (!selection.IsNewer || selection.Release is not { } available)
        {
            await machine.NoUpdateAsync().ConfigureAwait(false);
            await DiscardAsync().ConfigureAwait(false);
            LogUpToDate(selection.Summary);
            return Publish(State with
            {
                Stage = machine.State,
                AvailableRelease = null,
                DownloadProgressPercent = 0,
                StatusMessage = selection.Summary,
                LastCheckedAt = now,
            });
        }

        await machine.OfferAsync(staged?.Version, available.Version).ConfigureAwait(false);
        var ready = machine.State == ApplicationUpdateStage.Ready;
        if (staged is not null && !ready)
        {
            await DiscardAsync().ConfigureAwait(false);
        }

        _availableAssets = selection.Assets;
        SavePersistedState(_persistedState with { AnnouncedVersion = available.Version, });
        LogUpdateAvailable(available.Version);
        var offerMessage = _updater.CanSelfUpdate ? selection.Summary : _updater.ManualUpdateReason ?? selection.Summary;
        return Publish(State with
        {
            Stage = machine.State,
            AvailableRelease = available,
            DownloadProgressPercent = ready ? 100 : 0,
            StatusMessage = ready ? current.StatusMessage : offerMessage,
            LastCheckedAt = now,
        });
    }

    private async Task<ApplicationUpdateState> DownloadAndStageAsync(
        AvailableReleaseInfo release, IReadOnlyList<GitHubReleaseAssetRecord> assets, CancellationToken cancellationToken)
    {
        var current = State;
        var machine = new ApplicationUpdateMachine(current.Stage);
        await machine.DownloadAsync().ConfigureAwait(false);
        await DiscardQuietlyAsync().ConfigureAwait(false);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _downloadCancellation = linkedCts;
        try
        {
            Publish(current with
            {
                Stage = machine.State,
                DownloadProgressPercent = 0,
                FailureMessage = null,
                StatusMessage = $"Downloading DevAgents {release.Version}...",
            });

            var outcome = await _updater.PrepareAsync(
                release,
                assets,
                percent =>
                {
                    var clamped = Math.Clamp(percent, 0, 100);
                    var snapshot = State;
                    if (!ReferenceEquals(_downloadCancellation, linkedCts) || snapshot.Stage != ApplicationUpdateStage.Downloading
                        || clamped == snapshot.DownloadProgressPercent)
                    {
                        return;
                    }

                    var next = snapshot with { DownloadProgressPercent = clamped, };
                    if (!ReferenceEquals(Interlocked.CompareExchange(ref _state, next, snapshot), snapshot))
                    {
                        return;
                    }

                    Changed?.Invoke(this, new(next));
                },
                linkedCts.Token).ConfigureAwait(false);

            await machine.FinishDownloadAsync(outcome.Status).ConfigureAwait(false);
            var ready = machine.State == ApplicationUpdateStage.Ready;
            var failed = machine.State == ApplicationUpdateStage.Failed;
            return Publish(current with
            {
                Stage = machine.State,
                DownloadProgressPercent = ready ? 100 : 0,
                FailureMessage = failed ? outcome.Message : null,
                StatusMessage = failed ? null : outcome.Message ?? (ready ? $"DevAgents {release.Version} is ready to install." : null),
            });
        }
        finally
        {
            _downloadCancellation = null;
            if (State.Stage == ApplicationUpdateStage.Downloading)
            {
                Publish(current);
            }
        }
    }

    private Task DiscardAsync()
    {
        _availableAssets = null;
        return DiscardQuietlyAsync();
    }

    private async Task DiscardQuietlyAsync()
    {
        try
        {
            await _updater.DiscardAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogCheckFailed(exception.Message);
        }
    }

    private (string? StatusMessage, string? FailureMessage) ProcessPreviousInstall()
    {
        var installing = _persistedState.InstallingVersion;
        if (string.IsNullOrWhiteSpace(installing))
        {
            return (null, null);
        }

        var comparison = VersionOrder.Instance.Compare(_options.CurrentVersion, installing);
        if (comparison >= 0)
        {
            SavePersistedState(_persistedState with { InstallingVersion = null, NotInstalledReason = null, });
            return ($"Updated to DevAgents {_options.CurrentVersion}.", null);
        }

        var reason = _persistedState.NotInstalledReason
            ?? $"DevAgents {installing} did not finish installing (still running {_options.CurrentVersion}).";
        SavePersistedState(_persistedState with { InstallingVersion = null, NotInstalledReason = null, });
        return (null, reason);
    }

    private ApplicationUpdatePreference ReadPreferenceSafe()
    {
        try
        {
            return _preferences.Read();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    private UpdatePersistedState ReadPersistedStateSafe()
    {
        try
        {
            return _stateStore.Read();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }

    private void SavePersistedState(UpdatePersistedState next)
    {
        _persistedState = next;
        try
        {
            _stateStore.Write(next);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogCheckFailed(exception.Message);
        }
    }

    private ApplicationUpdateState Publish(ApplicationUpdateState next)
    {
        Volatile.Write(ref _state, next);
        Changed?.Invoke(this, new(next));
        return next;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Update check: {Message}")]
    private partial void LogUpToDate(string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Update available: DevAgents {Version}.")]
    private partial void LogUpdateAvailable(string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Restarting to install DevAgents {Version}.")]
    private partial void LogRestartingToInstall(string version);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Update check or operation failed: {Message}")]
    private partial void LogCheckFailed(string message);
}