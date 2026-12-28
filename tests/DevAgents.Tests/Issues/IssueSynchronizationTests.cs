// -----------------------------------------------------------------------
// <copyright file="IssueSynchronizationTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Tests;

internal sealed class IssueSynchronizationTests
{
    [Test]
    public async Task FetchesMissingTargetRevisionBeforePublishingGuidanceStatusAsync()
    {
        using var fixture = new WorkspaceFixture() { GuidanceRevisionAvailable = false, FetchRevisionSucceeds = true, };
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var observation = fixture.Service.State.Projects.Single();
        await Assert.That(observation.Guidance?.RevisionAvailable).IsTrue();
        await Assert.That(fixture.FetchedRevision).IsEqualTo(observation.Guidance?.Revision);
        await Assert.That(fixture.FetchedRepository).IsEqualTo(new Uri("https://github.com/owner/repo.git"));
        await Assert.That(observation.Diagnostic).IsNull();

        fixture.GuidanceRevisionAvailable = false;
        fixture.FetchRevisionSucceeds = false;
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        observation = fixture.Service.State.Projects.Single();
        await Assert.That(observation.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(observation.Guidance?.RevisionAvailable).IsFalse();
        await Assert.That(observation.Diagnostic).Contains("could not be fetched");
    }

    [Test]
    public async Task CompleteObservationSurvivesTemporaryFailureButCannotSupplyCurrentCandidatesAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var initial = fixture.Service.State.Projects[0];
        await Assert.That(initial.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(initial.Issues.Issues[0].IsCandidate).IsTrue();
        fixture.Failure = new("Temporary failure.", false, true);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var stale = fixture.Service.State.Projects[0].Issues;
        await Assert.That(stale.State).IsEqualTo(IssueSyncState.Stale);
        await Assert.That(stale.FinishedAt).IsEqualTo(initial.Issues.FinishedAt);
        await Assert.That(stale.Issues[0].IsCandidate).IsFalse();
        var reads = fixture.Reads;
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(reads);
    }

    [Test]
    public async Task RemovalFencesLateProviderAndCoalescesConcurrentReadsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = fixture.Service.RefreshAsync(identity, CancellationToken.None);
        await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var second = fixture.Service.RefreshAsync(identity, CancellationToken.None);
        await fixture.Service.RemoveAsync(identity, CancellationToken.None).ConfigureAwait(false);
        fixture.IssueGate.SetResult();
        await Task.WhenAll(first, second).ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(2);
        await Assert.That(fixture.Service.State.Projects.Count).IsEqualTo(0);
    }

    [Test]
    public async Task SettingsPersistIntervalAndIgnoreLegacyIntakeWithoutProviderReadAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects[0].Registration;
        await fixture.Service.UpdateSettingsAsync(project with
        {
            Intake = new(AssigneeMode.SpecificAccount, 99, [3,], null),
            IssueSyncIntervalSeconds = 120,
        }, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects[0].Issues.Issues[0].IsCandidate).IsTrue();
        await Assert.That(fixture.Reads).IsEqualTo(1);
        var issueObservation = fixture.Service.State.Projects[0].Issues;
        await fixture.Service.DiscoverAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(1);
        await Assert.That(fixture.Service.State.Projects[0].Issues).IsEqualTo(issueObservation);
        await fixture.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.OpenAsync(fixture.Root, CancellationToken.None).ConfigureAwait(false);
        await fixture.Service.RefreshDueAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Service.State.Projects[0].Registration.IssueSyncIntervalSeconds).IsEqualTo(120);
        await Assert.That(fixture.Reads).IsEqualTo(2);
    }

    [Test]
    public async Task QueuedSelectionDoesNotRefreshADisposedWorkspaceAsync()
    {
        var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task pending;
        using (var fixture = new WorkspaceFixture())
        {
            var identity = await fixture.RegisterAsync().ConfigureAwait(false);
            var service = fixture.Service;
            pending = Task.Run(async () =>
            {
                await queued.Task.ConfigureAwait(false);
                await service.RefreshIfDueAsync(identity, CancellationToken.None).ConfigureAwait(false);
            });
        }

        queued.SetResult();
        await pending.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    [Test]
    public async Task WorkspaceDisposalStopsAnActiveRefreshMonitorAsync()
    {
        var fixture = new WorkspaceFixture();
        Task monitor;
        using (fixture)
        {
            monitor = fixture.Service.MonitorAsync(CancellationToken.None);
        }

        await monitor.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
    }

    [Test]
    public async Task DelayedWindowCloseAfterWorkspaceDisposalCompletesAsync()
    {
        var fixture = new WorkspaceFixture();
        var service = fixture.Service;
        using (fixture)
        {
            await fixture.RegisterAsync().ConfigureAwait(false);
        }

        await service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task QueuedSelectionRefreshAfterWorkspaceDisposalDoesNotAccessTheProviderAsync()
    {
        Func<Task> refresh;
        int reads;
        var fixture = new WorkspaceFixture();
        using (fixture)
        {
            var identity = await fixture.RegisterAsync().ConfigureAwait(false);
            var service = fixture.Service;
            reads = fixture.Reads;
            refresh = () => service.RefreshIfDueAsync(identity, CancellationToken.None);
        }

        await refresh().ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(reads);
    }

    [Test]
    public async Task SelectionRefreshReusesFreshDataAndCoalescesDueReadsAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        await Assert.That(registration.IssueSyncIntervalSeconds).IsEqualTo(300);
        await fixture.Service.RefreshIfDueAsync(identity, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(fixture.Reads).IsEqualTo(1);
        await fixture.Service.UpdateSettingsAsync(registration with { IssueSyncIntervalSeconds = 1, }, CancellationToken.None)
            .ConfigureAwait(false);
        await Task.Delay(TimeSpan.FromMilliseconds(1100)).ConfigureAwait(false);
        fixture.IssueGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var open = fixture.Issues.Single();
        fixture.Issues = [open, open with { Id = 92, Number = 2, State = "closed", },];
        var first = fixture.Service.RefreshIfDueAsync(identity, CancellationToken.None);
        try
        {
            await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await Assert.That(fixture.Service.State.Projects.Single().Issues.State).IsEqualTo(IssueSyncState.Stale);
            var second = fixture.Service.RefreshIfDueAsync(identity, CancellationToken.None);
            fixture.IssueGate.TrySetResult();
            await Task.WhenAll(first, second).ConfigureAwait(false);
            await Assert.That(fixture.Reads).IsEqualTo(2);
            await Assert.That(fixture.Service.State.Projects.Single().Issues.Issues.Single().Issue.IsOpen).IsTrue();
        }
        finally
        {
            fixture.IssueGate.TrySetResult();
            await first.ConfigureAwait(false);
        }
    }

    [Test]
    public async Task CredentialRotationDiscardsAnObsoleteRefreshAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections[0].Connection;
        var oldGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.IssueGate = oldGate;
        fixture.IssueStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var obsolete = fixture.Service.RefreshAsync(identity, CancellationToken.None);
        await fixture.IssueStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        fixture.IssueGate = null;
        fixture.Issues = [];
        await fixture.Service.ConnectAsync("rotated-token", true, connection.Id, CancellationToken.None).ConfigureAwait(false);
        oldGate.SetResult();
        await obsolete.ConfigureAwait(false);
        var current = fixture.Service.State.Projects[0].Issues;
        await Assert.That(current.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(current.Issues.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ExplicitAccountCheckInvalidatesPreviouslyFreshIssuesAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var connection = fixture.Service.State.Connections[0].Connection;
        fixture.AccountId = 99;
        await Assert.That(() => fixture.Service.RegisterAsync(fixture.Checkout, "origin", connection.Id, false, CancellationToken.None))
            .Throws<ProviderReadException>();
        await Assert.That(fixture.Service.State.Projects[0].Issues.State).IsEqualTo(IssueSyncState.Disconnected);
        await Assert.That(fixture.Service.State.Projects[0].Issues.Issues.Count).IsEqualTo(0);
    }

    [Test]
    public async Task CorruptExternalManifestReportsMetadataConflictWithoutLosingObservationAsync()
    {
        using var fixture = new WorkspaceFixture();
        var identity = await fixture.RegisterAsync().ConfigureAwait(false);
        fixture.Repository = fixture.Repository with { FullName = "owner/renamed", };
        await File.WriteAllTextAsync(Path.Combine(fixture.Checkout, ".devagents", "project.json"), "{").ConfigureAwait(false);
        await fixture.Service.RefreshAsync(identity, CancellationToken.None).ConfigureAwait(false);
        var project = fixture.Service.State.Projects[0];
        await Assert.That(project.Diagnostic).IsEqualTo("Workspace metadata changed externally. Reopen the workspace.");
        await Assert.That(project.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(project.Registration.LastKnownFullName).IsEqualTo("owner/repo");
    }
}