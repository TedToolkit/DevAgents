// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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

    private string? _readyVersion;

    private IReadOnlyList<GitHubReleaseAssetRecord>? _availableAssets;

    private bool _restartToUpdate;

    private DateTimeOffset? _lastCheckedAt;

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
            _lastCheckedAt);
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
            if (_readyVersion is not null && State.Stage == ApplicationUpdateStage.Ready)
            {
                return State;
            }

            if (!_updater.CanSelfUpdate)
            {
                return State;
            }

            if (State.AvailableRelease is { } release && _availableAssets is { Count: > 0, } assets)
            {
                return await DownloadAndStageAsync(
                    release,
                    assets,
                    _lastCheckedAt ?? _time.GetUtcNow(),
                    cancellationToken).ConfigureAwait(false);
            }

            var checkedState = await CheckForUpdatesCoreAsync(true, cancellationToken).ConfigureAwait(false);
            if (checkedState.Stage == ApplicationUpdateStage.Available
                && checkedState.AvailableRelease is { } refreshedRelease
                && _availableAssets is { Count: > 0, } refreshedAssets)
            {
                return await DownloadAndStageAsync(
                    refreshedRelease,
                    refreshedAssets,
                    _lastCheckedAt ?? _time.GetUtcNow(),
                    cancellationToken).ConfigureAwait(false);
            }

            return checkedState;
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
            if (_readyVersion is null || current.AvailableRelease is not { } ready || !_updater.CanSelfUpdate)
            {
                return new(false, false, "No downloaded update is ready to install.");
            }

            if (current.Stage == ApplicationUpdateStage.Restarting)
            {
                return new(true, false, "Restarting to install update.");
            }

            _restartToUpdate = true;
            SavePersistedState(_persistedState with
            {
                InstallingVersion = ready.Version,
                NotInstalledReason = null,
            });
            Publish(current with
            {
                Stage = ApplicationUpdateStage.Restarting,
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

        var triggerCheck = false;
        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var previous = State.Preference;
            _preferences.Write(preference);

            Publish(State with
            {
                Preference = preference,
                FailureMessage = null,
            });

            if (!preference.CheckForUpdates)
            {
                await CancelAndDiscardAsync().ConfigureAwait(false);
                Publish(State with
                {
                    Stage = ApplicationUpdateStage.Idle,
                    AvailableRelease = null,
                    DownloadProgressPercent = 0,
                    StatusMessage = null,
                });
                return State;
            }

            if (previous.Channel != preference.Channel)
            {
                await CancelAndDiscardAsync().ConfigureAwait(false);
                Publish(State with
                {
                    Stage = ApplicationUpdateStage.Idle,
                    AvailableRelease = null,
                    DownloadProgressPercent = 0,
                    StatusMessage = null,
                });
                triggerCheck = true;
            }
            else if (!previous.CheckForUpdates)
            {
                triggerCheck = true;
            }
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
        if (_readyVersion is null || State.AvailableRelease is not { } ready || !_updater.CanSelfUpdate)
        {
            return;
        }

        SavePersistedState(_persistedState with
        {
            InstallingVersion = ready.Version,
            NotInstalledReason = null,
        });
    }

    public void InstallPendingOnExit()
    {
        if (_readyVersion is null || !_updater.CanSelfUpdate)
        {
            return;
        }

        _updater.Install(_restartToUpdate, reason => _stateStore.RecordNotInstalled(reason));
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
        if (_lastCheckedAt is not null && (_time.GetUtcNow() - _lastCheckedAt.Value) < _options.EffectiveCheckInterval)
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
        Publish(current with
        {
            Stage = ApplicationUpdateStage.Checking,
            FailureMessage = null,
            StatusMessage = "Checking for updates...",
        });

        try
        {
            var feed = await _feedClient.ListReleasesAsync(_options.ReleasesApiUri, cancellationToken)
                .ConfigureAwait(false);
            if (!feed.Found)
            {
                LogCheckFailed(feed.FailureReason ?? "Unknown error");
                return Publish(State with
                {
                    Stage = userInitiated || State.AvailableRelease is not null
                        ? ApplicationUpdateStage.Failed
                        : ApplicationUpdateStage.Idle,
                    FailureMessage = userInitiated ? feed.FailureReason : null,
                    StatusMessage = null,
                });
            }

            var now = _time.GetUtcNow();
            _lastCheckedAt = now;

            var selection = ReleaseAssetSelector.Evaluate(
                feed.Releases,
                _options.CurrentVersion,
                State.Preference.Channel,
                _options.ReleasesPageUri,
                ReleaseAssetSelector.ThisSystemsAsset());

            if (!selection.IsNewer || selection.Release is not { } available)
            {
                await CancelAndDiscardAsync().ConfigureAwait(false);
                LogUpToDate(selection.Summary);
                return Publish(State with
                {
                    Stage = ApplicationUpdateStage.UpToDate,
                    AvailableRelease = null,
                    DownloadProgressPercent = 0,
                    StatusMessage = selection.Summary,
                    FailureMessage = null,
                    LastCheckedAt = now,
                });
            }

            SavePersistedState(_persistedState with { AnnouncedVersion = available.Version, });
            LogUpdateAvailable(available.Version);

            if (string.Equals(_readyVersion, available.Version, StringComparison.Ordinal))
            {
                _availableAssets = selection.Assets;
                return Publish(State with
                {
                    Stage = ApplicationUpdateStage.Ready,
                    AvailableRelease = available,
                    DownloadProgressPercent = 100,
                    LastCheckedAt = now,
                });
            }

            _availableAssets = selection.Assets;
            return Publish(State with
            {
                Stage = ApplicationUpdateStage.Available,
                AvailableRelease = available,
                DownloadProgressPercent = 0,
                StatusMessage = _updater.CanSelfUpdate ? selection.Summary : (_updater.ManualUpdateReason ?? selection.Summary),
                FailureMessage = null,
                LastCheckedAt = now,
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or TimeoutException)
        {
            LogCheckFailed(exception.Message);
            return Publish(State with
            {
                Stage = userInitiated || State.AvailableRelease is not null
                    ? ApplicationUpdateStage.Failed
                    : ApplicationUpdateStage.Idle,
                FailureMessage = userInitiated ? exception.Message : null,
                StatusMessage = null,
            });
        }
    }

    private async Task<ApplicationUpdateState> DownloadAndStageAsync(
        AvailableReleaseInfo release,
        IReadOnlyList<GitHubReleaseAssetRecord> assets,
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken)
    {
        await CancelAndDiscardAsync().ConfigureAwait(false);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _downloadCancellation = linkedCts;

        Publish(State with
        {
            Stage = ApplicationUpdateStage.Downloading,
            AvailableRelease = release,
            DownloadProgressPercent = 0,
            FailureMessage = null,
            StatusMessage = $"Downloading DevAgents {release.Version}...",
            LastCheckedAt = checkedAt,
        });

        try
        {
            var outcome = await _updater.PrepareAsync(
                release,
                assets,
                percent =>
                {
                    var clamped = Math.Clamp(percent, 0, 100);
                    if (State.Stage != ApplicationUpdateStage.Downloading || clamped == State.DownloadProgressPercent)
                    {
                        return;
                    }

                    Publish(State with { DownloadProgressPercent = clamped, });
                },
                linkedCts.Token).ConfigureAwait(false);

            if (outcome.Status == UpdaterPrepareStatus.Ready)
            {
                _readyVersion = release.Version;
                return Publish(State with
                {
                    Stage = ApplicationUpdateStage.Ready,
                    AvailableRelease = release,
                    DownloadProgressPercent = 100,
                    StatusMessage = outcome.Message ?? $"DevAgents {release.Version} is ready to install.",
                    FailureMessage = null,
                    LastCheckedAt = checkedAt,
                });
            }

            if (outcome.Status == UpdaterPrepareStatus.Unavailable)
            {
                return Publish(State with
                {
                    Stage = ApplicationUpdateStage.Available,
                    AvailableRelease = release,
                    DownloadProgressPercent = 0,
                    StatusMessage = outcome.Message,
                    FailureMessage = null,
                    LastCheckedAt = checkedAt,
                });
            }

            return Publish(State with
            {
                Stage = ApplicationUpdateStage.Failed,
                AvailableRelease = release,
                DownloadProgressPercent = 0,
                FailureMessage = outcome.Message,
                StatusMessage = null,
                LastCheckedAt = checkedAt,
            });
        }
        finally
        {
            if (ReferenceEquals(_downloadCancellation, linkedCts))
            {
                _downloadCancellation = null;
            }
        }
    }

    private async Task CancelAndDiscardAsync()
    {
        if (_downloadCancellation is { } cts)
        {
            await cts.CancelAsync().ConfigureAwait(false);
        }

        _readyVersion = null;
        _availableAssets = null;
        _restartToUpdate = false;
        await _updater.DiscardAsync(CancellationToken.None).ConfigureAwait(false);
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