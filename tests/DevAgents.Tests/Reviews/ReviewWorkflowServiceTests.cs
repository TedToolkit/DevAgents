// -----------------------------------------------------------------------
// <copyright file="ReviewWorkflowServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Agents.Review;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.BulkActions;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Reviews;
using DevAgents.Application.Tasks;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Reviews;
using DevAgents.Infrastructure.Tasks;
using DevAgents.Infrastructure.Workspaces;

namespace DevAgents.Tests;

internal sealed class ReviewWorkflowServiceTests
{
    [Test]
    public async Task AggregateSnapshotSyncWritesBothWorkspaceOwnersAsync()
    {
        using var first = new WorkspaceFixture();
        using var second = new WorkspaceFixture();
        var project = await first.RegisterAsync().ConfigureAwait(false);
        var workspace = first.Service;
        var firstId = workspace.State.Projects.Single().Registration.ProjectStateId;
        var connection = workspace.State.Connections.Single().Connection.Id;
        try
        {
            await workspace.OpenAsync(second.Root, CancellationToken.None).ConfigureAwait(false);
            await workspace.RegisterAsync(second.Checkout, "origin", connection, false, CancellationToken.None).ConfigureAwait(false);
            var secondId = workspace.State.Projects.Single().Registration.ProjectStateId;
            var request = new NativePullRequest(301, 42, "Review", "Body", new("https://github.com/owner/repo/pull/42"),
                "open", "feature", "main", "head-1", false, [], [], [], null, DateTimeOffset.UnixEpoch);
            var target = new BulkActionTarget(BulkTargetKind.Review, project, request.Number,
                ReviewStatus: ReviewExecutionStatus.Idle, ProjectStateId: firstId, WorkspaceRoot: first.Root,
                PullRequest: request, IsAggregate: true);
            var gateway = new FakeReviewAgentGateway();
            var store = new FileTaskRepository();
            var tasks = new TaskPreparationService(workspace, store, gateway, TimeProvider.System);
            var issues = new DevAgents.Application.Issues.ManagedIssueService(workspace,
                new FileManagedIssueRepository(), store, gateway, TimeProvider.System);
            var rounds = new FileReviewRoundRepository();
            using var workflow = new ReviewWorkflowService(workspace, rounds,
                [new FakeReviewProviderClient(),], gateway, issues, TimeProvider.System);
            var service = new BulkActionService();
            var preview = service.Preview([target, target with { ProjectStateId = secondId, WorkspaceRoot = second.Root, },])
                .Single(item => item.Operation == BulkOperation.ReviewSyncSnapshot);
            var results = await service.ExecuteAsync(preview, true, tasks, workflow, TaskPreparationGranularity.Auto,
                null, CancellationToken.None).ConfigureAwait(false);

            await Assert.That(results.Count(item => item.Outcome == BulkActionOutcome.Succeeded)).IsEqualTo(2)
                .Because(string.Join(", ", results.Select(item => $"{item.Target.ProjectStateId} {item.Outcome} {item.Reason}")));
            await Assert.That(workspace.State.Root).IsEqualTo(second.Root);
            foreach (var (id, checkout) in new[] { (firstId, first.Checkout), (secondId, second.Checkout), })
            {
                var state = await rounds.ReadAsync(id, project, checkout, request.Number, CancellationToken.None).ConfigureAwait(false);
                await Assert.That(state?.LatestRound?.Stage).IsEqualTo(ReviewRoundStage.Synced);
            }
        }
        finally
        {
            await workspace.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task BulkReviewRejectsAnotherRegistrationAfterWorkspaceSwitchAsync()
    {
        using var first = new WorkspaceFixture();
        using var second = new WorkspaceFixture();
        var project = await first.RegisterAsync().ConfigureAwait(false);
        await Assert.That(await second.RegisterAsync().ConfigureAwait(false)).IsEqualTo(project);
        await second.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        var request = new NativePullRequest(301, 42, "Review", "Body", new("https://github.com/owner/repo/pull/42"),
            "open", "feature", "main", "sha", false, [], [], [], null, DateTimeOffset.UnixEpoch);
        var target = new BulkActionTarget(BulkTargetKind.Review, project, request.Number,
            ProjectStateId: first.Service.State.Projects.Single().Registration.ProjectStateId, WorkspaceRoot: first.Root);
        var gateway = new FakeReviewAgentGateway();
        var issues = new DevAgents.Application.Issues.ManagedIssueService(first.Service,
            new FileManagedIssueRepository(), new FileTaskRepository(), gateway, TimeProvider.System);
        using var workflow = new ReviewWorkflowService(first.Service, new FileReviewRoundRepository(),
            [new FakeReviewProviderClient(),], gateway, issues, TimeProvider.System);
        await workflow.InWorkspaceAsync(target, () => workflow.ReadStateAsync(project, request, CancellationToken.None))
            .ConfigureAwait(false);
        try
        {
            await workflow.InWorkspaceAsync(target, async () =>
            {
                await first.Service.OpenAsync(second.Root, CancellationToken.None).ConfigureAwait(false);
                return await workflow.ReadStateAsync(project, request, CancellationToken.None).ConfigureAwait(false);
            }).ConfigureAwait(false);

            await Assert.That(() => workflow.InWorkspaceAsync(target,
                () => workflow.StartReviewAsync(project, request, CancellationToken.None))).Throws<KeyNotFoundException>();
        }
        finally
        {
            // The first service now owns background work in the second fixture's directory.
            await first.Service.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task SyncAiReviewTriagePublishWithStaleHeadGeneralFallbackAndReReviewAsync()
    {
        using var fixture = new WorkspaceFixture();
        var pr = CreatePullRequest();
        fixture.PullRequests = [pr,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;

        var issueRepo = new FileManagedIssueRepository();
        var taskRepo = new FileTaskRepository();
        var roundRepo = new FileReviewRoundRepository();
        var agentGateway = new FakeReviewAgentGateway();
        var managedIssues = new DevAgents.Application.Issues.ManagedIssueService(
            fixture.Service, issueRepo, taskRepo, agentGateway, TimeProvider.System);
        var providerClient = new FakeReviewProviderClient();
        using var service = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);

        // 1. Sync Snapshot -> creates r1
        var (state1, snapshot1, round1) = await service.SyncSnapshotRoundAsync(project, pr, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(round1.RoundNumber).IsEqualTo(1);
        await Assert.That(round1.Stage).IsEqualTo(ReviewRoundStage.Synced);
        await Assert.That(service.GetExecutionSummaries().Single().Status).IsEqualTo(state1.ExecutionStatus);
        await Assert.That(state1.ManagedReviewId).IsNotNull();
        await Assert.That(snapshot1.HeadSha).IsEqualTo("head-1");

        // 2. Run AI Review -> read-only permit, default selections, deduplication, categories & missing items
        agentGateway.NextPayload = new(
            "RequestChanges",
            "Found one blocking bug and one nit.",
            [
                new("Blocking", "src/App.cs", "Null reference when token is missing.", "if (token is null) return;",
                    "Guard missing token", 11, 11, "Right", "fp-null", "CodeDefect"),
                new("Blocking", "src/App.cs", "Duplicate finding.", null,
                    "Guard missing token", 11, 11, "Right", "fp-null", "CodeDefect"),
                new("Nit", "src/App.cs", "Rename local variable.", null,
                    "Minor naming nit", 999, 999, "Right", "fp-nit", "Architecture"),
                new("Warning", "src/App.cs", "Out of hunk warning.", null,
                    "Out of hunk note", 500, 500, "Right", "fp-ooh", "MissingVerification"),
            ],
            [
                new("thread-own", "Addressed", "Fixed in line 11."),
                new("thread-other", "Addressed", "Looks fixed."),
                new("thread-open", "StillOpen", "Not fixed yet."),
            ],
            ["Add unit test for empty token handling",]);

        var formatted = ReviewPayloadFormatter.FormatFindingsMarkdown(agentGateway.NextPayload);
        await Assert.That(formatted).Contains("Missing / Incomplete Items");
        await Assert.That(formatted).Contains("Add unit test for empty token handling");
        await Assert.That(formatted).Contains("MissingVerification");

        var state2 = await service.RunAiReviewAsync(project, pr, 1, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(agentGateway.LastPermit).IsNotNull();
        await Assert.That(agentGateway.LastPermit!.ReadOnlyFrame).IsTrue();
        await Assert.That(agentGateway.LastPermit.GrantedEffects)
            .IsEqualTo(AgentEffect.ReadRepositoryRevision | AgentEffect.InspectSemanticCode);
        await Assert.That(agentGateway.LastPermit.AllowsWrite).IsFalse();

        var triageRound = state2.Rounds.Single();
        await Assert.That(triageRound.Stage).IsEqualTo(ReviewRoundStage.Triage);
        await Assert.That(triageRound.Findings.Count).IsEqualTo(3);
        await Assert.That(triageRound.Findings[0].IsSelected).IsTrue();
        await Assert.That(triageRound.Findings[0].Category).IsEqualTo(ReviewFindingCategory.CodeDefect);
        await Assert.That(triageRound.Findings[1].IsSelected).IsFalse(); // Nit opt-in
        await Assert.That(triageRound.Findings[1].Category).IsEqualTo(ReviewFindingCategory.Architecture);
        await Assert.That(triageRound.Findings[2].IsSelected).IsTrue(); // Warning selected
        await Assert.That(triageRound.Findings[2].Category).IsEqualTo(ReviewFindingCategory.MissingVerification);
        await Assert.That(triageRound.MissingItems).IsNotNull();
        await Assert.That(triageRound.MissingItems!.Count).IsEqualTo(1);

        var ownEval = triageRound.ThreadEvaluations.Single(e => e.ThreadId == "thread-own");
        var otherEval = triageRound.ThreadEvaluations.Single(e => e.ThreadId == "thread-other");
        var openEval = triageRound.ThreadEvaluations.Single(e => e.ThreadId == "thread-open");
        await Assert.That(ownEval.SelectedToResolve).IsTrue();
        await Assert.That(otherEval.SelectedToResolve).IsFalse(); // Other reviewer's thread unchecked by default
        await Assert.That(openEval.SelectedToResolve).IsFalse();

        // 3. Save Triage
        var triageInputs = triageRound.Findings.Select(f =>
            new ReviewFindingTriageInput(f.Id, f.Id == triageRound.Findings[0].Id ? "Edited blocking body" : f.Body, f.IsSelected, false))
            .ToArray();
        var state3 = await service.SaveTriageAsync(
            project,
            pr,
            new ReviewTriageUpdate(1, "Updated summary", ReviewVerdict.RequestChanges, triageInputs,
                new Dictionary<string, bool>(StringComparer.Ordinal) { ["thread-own"] = true, }),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state3.Rounds.Single().TriageSummary).IsEqualTo("Updated summary");

        // 4a. Stale-head protection
        providerClient.CurrentHeadSha = "head-2";
        var staleResult = await service.PublishAndResolveAsync(
            project,
            pr,
            new ReviewPublishRequest(1, "head-1", "Updated summary", ReviewVerdict.RequestChanges, triageInputs, ["thread-own",]),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(staleResult.Succeeded).IsFalse();
        await Assert.That(staleResult.IsStaleHead).IsTrue();
        await Assert.That(staleResult.CurrentRemoteHeadSha).IsEqualTo("head-2");
        await Assert.That(providerClient.PublishCount).IsEqualTo(0);

        // 4b. Force publish with out-of-hunk General fallback + thread resolution
        var publishResult = await service.PublishAndResolveAsync(
            project,
            pr,
            new ReviewPublishRequest(
                1, "head-1", "Updated summary", ReviewVerdict.RequestChanges, triageInputs, ["thread-own",],
                AllowForceWhenHeadChanged: true),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(publishResult.Succeeded).IsTrue();
        await Assert.That(providerClient.PublishCount).IsEqualTo(1);
        await Assert.That(providerClient.LastPublishedPayload!.InlineComments.Count).IsEqualTo(1);
        await Assert.That(providerClient.LastPublishedPayload.SummaryBody).Contains("Out of hunk note");
        await Assert.That(publishResult.Round.Stage).IsEqualTo(ReviewRoundStage.Published);
        await Assert.That(publishResult.Round.Receipt!.FallbackGeneralCount).IsEqualTo(1);
        await Assert.That(publishResult.Round.Receipt.ResolvedThreadCount).IsEqualTo(1);

        // Published round is read-only
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveTriageAsync(
                project,
                pr,
                new ReviewTriageUpdate(1, "Mutate", ReviewVerdict.Approve, [], new Dictionary<string, bool>()),
                CancellationToken.None));

        // 5. Multi-round re-review detects new commits
        var updatedPr = pr with { HeadSha = "head-2", };
        var readUpdated = await service.ReadStateAsync(project, updatedPr, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(readUpdated.HasNewCommitsSinceLatestRound).IsTrue();

        providerClient.SnapshotHeadSha = "head-2";
        var (stateR2, _, round2) = await service.SyncSnapshotRoundAsync(project, updatedPr, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(round2.RoundNumber).IsEqualTo(2);
        await Assert.That(stateR2.Rounds.Count).IsEqualTo(2);
        await Assert.That(stateR2.HasNewCommitsSinceLatestRound).IsFalse();
    }

    [Test]
    public async Task ReviewReadersShareDeleteAccessWithAtomicReplacementAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var registration = fixture.Service.State.Projects.Single().Registration;
        var id = registration.ProjectStateId;
        var project = registration.Identity;
        var repository = new FileReviewRoundRepository();
        var state = new ReviewWorkspaceState(project, 301, 52, new("https://github.com/owner/repo/pull/52"), null, "head", []);
        await repository.SaveAsync(id, project, fixture.Checkout, state, CancellationToken.None).ConfigureAwait(false);

        // Hold DELETE access on the fixture file to reproduce the Windows rename window deterministically.
        var path = ProjectStoragePaths.ReviewRoundFile(fixture.Checkout, 52);
        var pending = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096,
            FileOptions.DeleteOnClose);
        await using var lifetime = pending.ConfigureAwait(false);
        var item = await repository.ReadAsync(id, project, fixture.Checkout, 52, CancellationToken.None).ConfigureAwait(false);
        var list = await repository.ListProjectStatesAsync(id, project, fixture.Checkout, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(item?.LatestObservedHeadSha).IsEqualTo("head");
        await Assert.That(list.Single().LatestObservedHeadSha).IsEqualTo("head");
    }

    [Test]
    public async Task StartPauseCancelEnforcesMaxConcurrentReviewsAndWorktreeLifecycleAsync()
    {
        using var fixture = new WorkspaceFixture();
        var pr1 = new NativePullRequest(
            401, 51, "PR 51", "Body 1", new("https://github.com/owner/repo/pull/51"), "open",
            "feat/51", "development", "head-51", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
        var pr2 = new NativePullRequest(
            402, 52, "PR 52", "Body 2", new("https://github.com/owner/repo/pull/52"), "open",
            "feat/52", "development", "head-52", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
        fixture.PullRequests = [pr1, pr2,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;

        var runtimeFixture = new RuntimeFixture() { Preference = new(RuntimeKind.Codex, MaxConcurrentReviews: 1), };
        using var runtime = runtimeFixture.CreateService();
        var issueRepo = new FileManagedIssueRepository();
        var taskRepo = new FileTaskRepository();
        var roundRepo = new FileReviewRoundRepository();
        var agentGateway = new FakeReviewAgentGateway()
        {
            FirstRunStarted = new(TaskCreationOptions.RunContinuationsAsynchronously),
            FirstRunGate = new(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var managedIssues = new DevAgents.Application.Issues.ManagedIssueService(
            fixture.Service, issueRepo, taskRepo, agentGateway, TimeProvider.System);
        var providerClient = new FakeReviewProviderClient();
        var worktreeManager = new FakeReviewWorktreeManager();
        using var service = new ReviewWorkflowService(
            fixture.Service,
            roundRepo,
            [providerClient,],
            agentGateway,
            managedIssues,
            TimeProvider.System,
            runtime: runtime,
            worktrees: worktreeManager);

        var started1 = await service.StartReviewAsync(project, pr1, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(started1.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Queued);
        await agentGateway.FirstRunStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        // PR 52 stays queued while MaxConcurrentReviews == 1 and PR 51 is running
        var started2 = await service.StartReviewAsync(project, pr2, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(started2.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Queued);
        await Task.Delay(50).ConfigureAwait(false);
        await Assert.That(agentGateway.StartedCount).IsEqualTo(1);
        await Assert.That(worktreeManager.EnsuredPullRequests.Count).IsEqualTo(1);
        await Assert.That(agentGateway.LastPermit!.WorkingDirectory).IsEqualTo(worktreeManager.LastWorktreePath);

        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.WorkflowChanged += (_, change) =>
        {
            if (change.PullRequestNumber != pr2.Number || change.Status != ReviewExecutionStatus.ReadyForTriage)
            {
                return;
            }

            ready.TrySetResult();
        };

        // Pause PR 51 -> releases concurrency slot so PR 52 runs and completes
        var paused1 = await service.PauseReviewAsync(project, pr1, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(paused1.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Paused);

        await ready.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        var final2 = await service.ReadStateAsync(project, pr2, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(final2.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.ReadyForTriage);

        // Cancel PR 51 -> transitions to Cancelled and cleans up isolated worktree
        var cancelled1 = await service.CancelReviewAsync(project, pr1, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(cancelled1.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Cancelled);
        await Assert.That(worktreeManager.RemovedPullRequests).Contains(51);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PublicationIsNeverReplayedAfterTimeoutAsync(bool published)
    {
        using var fixture = new WorkspaceFixture();
        var pr = CreatePullRequest();
        fixture.PullRequests = [pr,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;

        var issueRepo = new FileManagedIssueRepository();
        var taskRepo = new FileTaskRepository();
        var roundRepo = new FileReviewRoundRepository();
        var agentGateway = new FakeReviewAgentGateway();
        var managedIssues = new DevAgents.Application.Issues.ManagedIssueService(
            fixture.Service, issueRepo, taskRepo, agentGateway, TimeProvider.System);
        var providerClient = new FakeReviewProviderClient();
        using var service = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);

        providerClient.TransientReads = 1;
        await service.SyncSnapshotRoundAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(providerClient.ReadCount).IsEqualTo(2);
        var request = new ReviewPublishRequest(1, "head-1", "Summary", ReviewVerdict.Comment, [], ["thread-own",], false);
        providerClient.PublishTimeout = !published;
        providerClient.ResolveTimeout = published;
        providerClient.PublicationGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var publishing = service.PublishAndResolveAsync(project, pr, request, CancellationToken.None);
        await providerClient.PublishStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        try
        {
            var pending = await service.ReadStateAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
            await Assert.That(pending.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Publishing);
            await Assert.That(() => service.PublishAndResolveAsync(project, pr, request, CancellationToken.None))
                .Throws<InvalidOperationException>();
        }
        finally
        {
            providerClient.PublicationGate.SetResult();
        }

        if (published)
        {
            var result = await publishing.ConfigureAwait(false);
            await Assert.That(result.Round.Stage).IsEqualTo(ReviewRoundStage.Published);
            await Assert.That(result.Round.Receipt!.FailedThreadResolutions.Single()).Contains("thread timeout");
        }
        else
        {
            await Assert.That(() => publishing).Throws<TimeoutException>();
        }

        using var reopened = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);
        var summaries = await reopened.LoadProjectSummariesAsync(project, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(summaries.Count).IsEqualTo(1);
        var saved = await reopened.ReadStateAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(saved.ExecutionStatus).IsEqualTo(published ? ReviewExecutionStatus.Published : ReviewExecutionStatus.Failed);
        if (!published)
        {
            await Assert.That(saved.LatestRound!.Diagnostic).Contains("publish timeout");
        }

        await Assert.That(() => reopened.PublishAndResolveAsync(project, pr, request, CancellationToken.None))
            .Throws<InvalidOperationException>();
        await Assert.That(providerClient.PublishCount).IsEqualTo(1);
    }

    [Test]
    [Arguments(ReviewRoundStage.Queued, ReviewExecutionStatus.ReadyForTriage)]
    [Arguments(ReviewRoundStage.RunningAiReview, ReviewExecutionStatus.Paused)]
    [Arguments(ReviewRoundStage.Publishing, ReviewExecutionStatus.Failed)]
    [Arguments(ReviewRoundStage.Cancelled, ReviewExecutionStatus.Cancelled)]
    public async Task OnlyPendingReviewResumesAfterRestartAsync(ReviewRoundStage stage, ReviewExecutionStatus expected)
    {
        using var fixture = new WorkspaceFixture();
        var pr = CreatePullRequest();
        fixture.PullRequests = [pr,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;

        var issueRepo = new FileManagedIssueRepository();
        var taskRepo = new FileTaskRepository();
        var roundRepo = new FileReviewRoundRepository();
        var agentGateway = new FakeReviewAgentGateway();
        var managedIssues = new DevAgents.Application.Issues.ManagedIssueService(
            fixture.Service, issueRepo, taskRepo, agentGateway, TimeProvider.System);
        var providerClient = new FakeReviewProviderClient();
        using var service = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);

        var (state, _, round) = await service.SyncSnapshotRoundAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        var projectId = fixture.Service.State.Projects.Single().Registration.ProjectStateId;
        await roundRepo.SaveAsync(projectId, project, fixture.Checkout,
            state with { Rounds = [round with { Stage = stage, },], }, CancellationToken.None).ConfigureAwait(false);
        using var reopened = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reopened.WorkflowChanged += (_, change) =>
        {
            if (change.Status != ReviewExecutionStatus.ReadyForTriage)
            {
                return;
            }

            ready.TrySetResult();
        };
        await reopened.LoadProjectSummariesAsync(project, CancellationToken.None).ConfigureAwait(false);
        await reopened.LoadProjectSummariesAsync(project, CancellationToken.None).ConfigureAwait(false);
        if (stage == ReviewRoundStage.Queued)
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }

        var saved = await reopened.ReadStateAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(saved.ExecutionStatus).IsEqualTo(expected);
        await Assert.That(saved.Rounds.Count).IsEqualTo(1);
        await Assert.That(agentGateway.StartedCount).IsEqualTo(stage == ReviewRoundStage.Queued ? 1 : 0);
        await Assert.That(providerClient.PublishCount).IsEqualTo(0);
    }

    private static NativePullRequest CreatePullRequest()
    {
        return new(
            301, 42, "Improve review flow", "PR body", new("https://github.com/owner/repo/pull/42"), "open",
            "feat/review", "development", "head-1", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
    }

    [Test]
    public async Task ExhaustedSnapshotRetriesFailTheQueuedRoundWithoutRunningTheAgentAsync()
    {
        using var fixture = new WorkspaceFixture();
        var pr = CreatePullRequest();
        fixture.PullRequests = [pr,];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration.Identity;
        var agent = new FakeReviewAgentGateway();
        var issues = new DevAgents.Application.Issues.ManagedIssueService(
            fixture.Service, new FileManagedIssueRepository(), new FileTaskRepository(), agent, TimeProvider.System);
        var provider = new FakeReviewProviderClient() { TransientReads = 3, };
        using var service = new ReviewWorkflowService(
            fixture.Service, new FileReviewRoundRepository(), [provider,], agent, issues, TimeProvider.System);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var states = new List<ReviewExecutionStatus>();
        service.WorkflowChanged += (_, change) =>
        {
            states.Add(change.Status);
            if (change.Status != ReviewExecutionStatus.Failed)
            {
                return;
            }

            failed.TrySetResult();
        };

        await service.StartReviewAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        var saved = await service.ReadStateAsync(project, pr, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(states.SequenceEqual([
            ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running,
            ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running,
            ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running,
            ReviewExecutionStatus.Failed,
        ])).IsTrue();
        await Assert.That(saved.ExecutionStatus).IsEqualTo(ReviewExecutionStatus.Failed);
        await Assert.That(saved.Rounds.Single().Diagnostic).IsEqualTo("temporary snapshot timeout");
        await Assert.That(agent.StartedCount).IsEqualTo(0);
    }

    private sealed class FakeReviewProviderClient : IReviewProviderClient
    {
        public RepositoryPlatform Platform
        {
            get
            {
                return RepositoryPlatform.GitHub;
            }
        }

        public string CurrentHeadSha { get; set; } = "head-1";

        public string SnapshotHeadSha { get; set; } = "head-1";

        public int TransientReads { get; set; }

        public int ReadCount { get; private set; }

        public bool PublishTimeout { get; set; }

        public bool ResolveTimeout { get; set; }

        public TaskCompletionSource? PublicationGate { get; set; }

        public TaskCompletionSource PublishStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int PublishCount { get; private set; }

        public ReviewProviderPublishPayload? LastPublishedPayload { get; private set; }

        public Task<ReviewSnapshot> FetchSnapshotAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            string token,
            NativeAccount? currentUser,
            CancellationToken cancellationToken)
        {
            if (++ReadCount <= TransientReads)
            {
                throw new TimeoutException("temporary snapshot timeout");
            }

            const string patch = """
                @@ -10,2 +10,3 @@
                 line10
                +line11
                 line12
                """;
            var files = new ReviewDiffFile[] { new("src/App.cs", TaskDeliveryDiffFileStatus.Modified, 1, 0, false, false, patch), };
            var threads = new ReviewNativeThread[]
            {
                new("thread-own", ReviewThreadState.Open, "src/App.cs", ReviewDiffSide.Right, 11, 11,
                    new(7, "owner"), [new("c1", new(7, "owner"), "Check null", DateTimeOffset.UtcNow),],
                    IsAuthoredByCurrentUser: true),
                new("thread-other", ReviewThreadState.Open, "src/App.cs", ReviewDiffSide.Right, 10, 10,
                    new(9, "alice"), [new("c2", new(9, "alice"), "Check naming", DateTimeOffset.UtcNow),],
                    IsAuthoredByCurrentUser: false),
                new("thread-open", ReviewThreadState.Open, "src/App.cs", ReviewDiffSide.Right, 12, 12,
                    new(9, "alice"), [new("c3", new(9, "alice"), "Add test", DateTimeOffset.UtcNow),],
                    IsAuthoredByCurrentUser: false),
            };
            return Task.FromResult(new ReviewSnapshot(
                pullRequestNumber, "base-0", SnapshotHeadSha, DateTimeOffset.UtcNow, files, threads, "Fake"));
        }

        public Task<string?> GetCurrentHeadShaAsync(
            RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken)
        {
            return Task.FromResult<string?>(CurrentHeadSha);
        }

        public async Task<ReviewProviderPublishResult> PublishReviewAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            ReviewProviderPublishPayload payload,
            string token,
            CancellationToken cancellationToken)
        {
            PublishCount++;
            LastPublishedPayload = payload;
            PublishStarted.TrySetResult();
            if (PublicationGate is not null)
            {
                await PublicationGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            if (PublishTimeout)
            {
                throw new TimeoutException("publish timeout");
            }

            return new("rev-100", new Dictionary<string, string?>(StringComparer.Ordinal), []);
        }

        public Task<IReadOnlyDictionary<string, string?>> ResolveThreadsAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            IReadOnlyList<string> threadIds,
            string token,
            CancellationToken cancellationToken)
        {
            if (ResolveTimeout)
            {
                throw new TimeoutException("thread timeout");
            }

            IReadOnlyDictionary<string, string?> dict = threadIds.ToDictionary(id => id, _ => (string?)null, StringComparer.Ordinal);
            return Task.FromResult(dict);
        }
    }

    private sealed class FakeReviewAgentGateway : IAgentExecutionGateway
    {
        private int _startedCount;

        public bool InteractiveBusy
        {
            get
            {
                return false;
            }
        }

        public int StartedCount
        {
            get
            {
                return Volatile.Read(ref _startedCount);
            }
        }

        public TaskCompletionSource? FirstRunStarted { get; set; }

        public TaskCompletionSource? FirstRunGate { get; set; }

        public DispatchPermit? LastPermit { get; private set; }

        public TaskReviewPayload? NextPayload { get; set; }

        public async Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
        {
            LastPermit = request.Permit;
            var count = Interlocked.Increment(ref _startedCount);
            if (count == 1 && FirstRunStarted is not null && FirstRunGate is not null)
            {
                FirstRunStarted.TrySetResult();
                await FirstRunGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            var json = JsonSerializer.Serialize(
                NextPayload ?? new("Approve", "LGTM"),
                AgentReviewJsonContext.Default.TaskReviewPayload);
            return new(
                RuntimeKind.Codex,
                "gpt-5",
                "medium",
                "sess-1",
                "run-1",
                AgentRunStatus.Completed,
                IsPartial: false,
                FinalResponse: json,
                ToolCalls: [],
                Diagnostic: null);
        }

        public Task ArchiveSessionAsync(
            RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
            CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }

    private sealed class FakeReviewWorktreeManager : IReviewWorktreeManager
    {
        public List<int> EnsuredPullRequests { get; } = [];

        public List<int> RemovedPullRequests { get; } = [];

        public string LastWorktreePath { get; private set; } = "";

        public Task<ReviewWorktreeHandle> EnsureReadOnlyWorktreeAsync(
            string checkout,
            RepositoryPlatform platform,
            int pullRequestNumber,
            string? sourceBranch,
            string? headSha,
            string? baseSha,
            string? token,
            CancellationToken cancellationToken)
        {
            EnsuredPullRequests.Add(pullRequestNumber);
            LastWorktreePath = Path.Combine(checkout, ".devagents", "review-worktrees", $"review-{pullRequestNumber}");
            return Task.FromResult(new ReviewWorktreeHandle(
                checkout, LastWorktreePath, headSha ?? "head", baseSha, IsIsolatedWorktree: true, Reused: false));
        }

        public Task RemoveWorktreeAsync(string checkout, int pullRequestNumber, CancellationToken cancellationToken)
        {
            RemovedPullRequests.Add(pullRequestNumber);
            return Task.CompletedTask;
        }
    }
}