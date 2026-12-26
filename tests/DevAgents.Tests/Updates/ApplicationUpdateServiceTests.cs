// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Updates;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests.Updates;

internal sealed class ApplicationUpdateServiceTests
{
    [Test]
    public async Task FullControlledUpdateJourneyPreservesSettingsAndVerifiesNextStartAsync()
    {
        var clock = new RuntimeTestClock(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var prefStore = new InMemoryPreferenceStore(new(true, UpdateChannel.Stable));
        var stateStore = new InMemoryStateStore();
        var feedClient = new FakeReleaseFeedClient(CreateRelease("2026.12.24.1", "Release 2026.12.24.1"));
        var updater = new FakeApplicationUpdater();

        using var service = CreateService("2026.12.23.0", prefStore, stateStore, feedClient, updater, clock);
        var restartRequested = false;
        service.RestartShutdownRequested += (_, _) => restartRequested = true;

        var checkedState = await service.CheckForUpdatesAsync(true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(checkedState.Stage).IsEqualTo(ApplicationUpdateStage.Available);
        await Assert.That(checkedState.AvailableRelease!.Version).IsEqualTo("2026.12.24.1");

        var downloadedState = await service.DownloadAvailableUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(downloadedState.Stage).IsEqualTo(ApplicationUpdateStage.Ready);
        await Assert.That(downloadedState.AvailableRelease!.Version).IsEqualTo("2026.12.24.1");

        var restartResult = await service.RequestRestartToUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(restartResult.Succeeded).IsTrue();
        await Assert.That(restartResult.ShouldCloseToInstall).IsTrue();
        await Assert.That(restartRequested).IsTrue();

        service.PrepareForWindowClose();
        service.InstallPendingOnExit();
        await Assert.That(updater.InstalledWithRestart).IsTrue();
        await Assert.That(stateStore.Read().InstallingVersion).IsEqualTo("2026.12.24.1");

        using var nextService = CreateService("2026.12.24.1", prefStore, stateStore, feedClient, updater, clock);
        await Assert.That(nextService.State.CurrentVersion).IsEqualTo("2026.12.24.1");
        await Assert.That(nextService.State.StatusMessage).Contains("Updated to DevAgents 2026.12.24.1");
        await Assert.That(nextService.State.Preference.Channel).IsEqualTo(UpdateChannel.Stable);
        await Assert.That(stateStore.Read().InstallingVersion).IsNull();
    }

    [Test]
    public async Task FailedDownloadIsRecoverableAndRetryableAsync()
    {
        var clock = new RuntimeTestClock(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var prefStore = new InMemoryPreferenceStore(new(true, UpdateChannel.Stable));
        var stateStore = new InMemoryStateStore();
        var feedClient = new FakeReleaseFeedClient(CreateRelease("2026.12.24.1", "Notes"));
        var updater = new FakeApplicationUpdater() { NextOutcome = UpdaterPrepareOutcome.Failed("SHA-256 checksum mismatch."), };

        using var service = CreateService("2026.12.23.0", prefStore, stateStore, feedClient, updater, clock);

        var availableState = await service.CheckForUpdatesAsync(true, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(availableState.Stage).IsEqualTo(ApplicationUpdateStage.Available);

        var failedState = await service.DownloadAvailableUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(failedState.Stage).IsEqualTo(ApplicationUpdateStage.Failed);
        await Assert.That(failedState.FailureMessage).Contains("checksum");

        updater.NextOutcome = UpdaterPrepareOutcome.Ready("Verified");
        var retried = await service.DownloadAvailableUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retried.Stage).IsEqualTo(ApplicationUpdateStage.Ready);
        await Assert.That(retried.FailureMessage).IsNull();
    }

    [Test]
    public async Task TurningOffAutoCheckDiscardsStagedUpdateAndChannelSwitchRechecksAsync()
    {
        var clock = new RuntimeTestClock(new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero));
        var prefStore = new InMemoryPreferenceStore(new(true, UpdateChannel.Stable));
        var stateStore = new InMemoryStateStore();
        var feedClient = new FakeReleaseFeedClient(CreateRelease("2026.12.24.1", "Notes"));
        var updater = new FakeApplicationUpdater();

        using var service = CreateService(
            "2026.12.23.0",
            prefStore,
            stateStore,
            feedClient,
            updater,
            clock,
            monitorPollInterval: TimeSpan.FromMinutes(30));

        using var monitorCts = new CancellationTokenSource();
        var monitorTask = service.MonitorAsync(monitorCts.Token);
        await Task.Delay(50).ConfigureAwait(false);
        await Assert.That(feedClient.ListCalls).IsEqualTo(1);
        await Assert.That(service.State.Stage).IsEqualTo(ApplicationUpdateStage.Available);

        var readyState = await service.DownloadAvailableUpdateAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(readyState.Stage).IsEqualTo(ApplicationUpdateStage.Ready);

        var offState = await service.SetPreferenceAsync(
            new(false, UpdateChannel.Stable), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(updater.Discarded).IsTrue();
        await Assert.That(offState.Stage).IsEqualTo(ApplicationUpdateStage.Idle);

        var onPrerelease = await service.SetPreferenceAsync(
            new(true, UpdateChannel.Prerelease), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(feedClient.ListCalls).IsEqualTo(2);
        await Assert.That(onPrerelease.Stage).IsEqualTo(ApplicationUpdateStage.Available);

        await monitorCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await monitorTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on test shutdown.
        }

        // A fresh session checks immediately on startup even right after a prior check.
        using var restartedService = CreateService(
            "2026.12.23.0",
            prefStore,
            stateStore,
            feedClient,
            updater,
            clock,
            monitorPollInterval: TimeSpan.FromMinutes(30));
        using var restartMonitorCts = new CancellationTokenSource();
        var restartMonitorTask = restartedService.MonitorAsync(restartMonitorCts.Token);
        await Task.Delay(50).ConfigureAwait(false);
        await Assert.That(feedClient.ListCalls).IsEqualTo(3);

        await restartMonitorCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await restartMonitorTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on test shutdown.
        }
    }

    private static ApplicationUpdateService CreateService(
        string version,
        IUpdatePreferenceStore preferences,
        IUpdateStateStore stateStore,
        IReleaseFeedClient feedClient,
        IApplicationUpdater updater,
        TimeProvider time,
        TimeSpan? monitorPollInterval = null)
    {
        return new(
            new(
                UpdateFeedOptions.DefaultReleasesApiUri,
                UpdateFeedOptions.DefaultReleasesPageUri,
                TimeSpan.FromSeconds(10),
                version,
                Path.GetTempPath(),
                MonitorPollInterval: monitorPollInterval),
            preferences,
            stateStore,
            feedClient,
            updater,
            time,
            NullLogger<ApplicationUpdateService>.Instance);
    }

    private static GitHubReleaseRecord CreateRelease(string version, string body)
    {
        var download = new Uri($"https://github.com/TedToolkit/DevAgents/releases/download/{version}/DevAgents-windows-x64.exe");
        return new(
            version,
            new($"https://github.com/TedToolkit/DevAgents/releases/tag/{version}"),
            false,
            false,
            [new("DevAgents-windows-x64.exe", download, 1024),],
            body);
    }

    private sealed class InMemoryPreferenceStore(ApplicationUpdatePreference initial) : IUpdatePreferenceStore
    {
        private ApplicationUpdatePreference _value = initial;

        public ApplicationUpdatePreference Read()
        {
            return _value;
        }

        public void Write(ApplicationUpdatePreference preference)
        {
            _value = preference;
        }
    }

    private sealed class InMemoryStateStore : IUpdateStateStore
    {
        private UpdatePersistedState _value = new();

        public UpdatePersistedState Read()
        {
            return _value;
        }

        public void Write(UpdatePersistedState state)
        {
            _value = state;
        }

        public void RecordNotInstalled(string reason)
        {
            _value = _value with { NotInstalledReason = reason, };
        }
    }

    private sealed class FakeReleaseFeedClient(GitHubReleaseRecord release) : IReleaseFeedClient
    {
        public int ListCalls { get; private set; }

        public Task<ReleaseFeedResponse> ListReleasesAsync(Uri listingUri, CancellationToken cancellationToken)
        {
            ListCalls++;
            return Task.FromResult(ReleaseFeedResponse.Success([release,]));
        }

        public Task<string> ReadAssetTextAsync(GitHubReleaseAssetRecord asset, CancellationToken cancellationToken)
        {
            return Task.FromResult("");
        }

        public Task<string> DownloadAssetAsync(
            GitHubReleaseAssetRecord asset,
            string destinationPath,
            Action<int>? progress,
            CancellationToken cancellationToken)
        {
            return Task.FromResult("");
        }
    }

    private sealed class FakeApplicationUpdater : IApplicationUpdater
    {
        public UpdaterPrepareOutcome NextOutcome { get; set; } = UpdaterPrepareOutcome.Ready("Staged");

        public bool Discarded { get; private set; }

        public bool? InstalledWithRestart { get; private set; }

        public bool CanSelfUpdate
        {
            get
            {
                return true;
            }
        }

        public string? InstalledLocation
        {
            get
            {
                return "C:\\Apps\\DevAgents";
            }
        }

        public string? ManualUpdateReason
        {
            get
            {
                return null;
            }
        }

        public Task<UpdaterPrepareOutcome> PrepareAsync(
            AvailableReleaseInfo release,
            IReadOnlyList<GitHubReleaseAssetRecord> assets,
            Action<int> progress,
            CancellationToken cancellationToken)
        {
            progress(100);
            return Task.FromResult(NextOutcome);
        }

        public Task DiscardAsync(CancellationToken cancellationToken)
        {
            Discarded = true;
            return Task.CompletedTask;
        }

        public void Install(bool restart, Action<string> recordNotInstalled)
        {
            InstalledWithRestart = restart;
        }
    }
}