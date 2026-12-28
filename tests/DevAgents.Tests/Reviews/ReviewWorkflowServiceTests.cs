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
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Reviews;
using DevAgents.Infrastructure.Issues;
using DevAgents.Infrastructure.Reviews;
using DevAgents.Infrastructure.Tasks;

namespace DevAgents.Tests;

internal sealed class ReviewWorkflowServiceTests
{
    [Test]
    public async Task SyncAiReviewTriagePublishWithStaleHeadGeneralFallbackAndReReviewAsync()
    {
        using var fixture = new WorkspaceFixture();
        var pr = new NativePullRequest(
            301, 42, "Improve review flow", "PR body", new("https://github.com/owner/repo/pull/42"), "open",
            "feat/review", "development", "head-1", false,
            [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow, new(8, "author1"));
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
        var service = new ReviewWorkflowService(
            fixture.Service, roundRepo, [providerClient,], agentGateway, managedIssues, TimeProvider.System);

        // 1. Sync Snapshot -> creates r1
        var (state1, snapshot1, round1) = await service.SyncSnapshotRoundAsync(project, pr, CancellationToken.None)
            .ConfigureAwait(false);
        await Assert.That(round1.RoundNumber).IsEqualTo(1);
        await Assert.That(round1.Stage).IsEqualTo(ReviewRoundStage.Synced);
        await Assert.That(state1.ManagedReviewId).IsNotNull();
        await Assert.That(snapshot1.HeadSha).IsEqualTo("head-1");

        // 2. Run AI Review -> read-only permit, default selections, deduplication
        agentGateway.NextPayload = new(
            "RequestChanges",
            "Found one blocking bug and one nit.",
            [
                new("Blocking", "src/App.cs", "Null reference when token is missing.", "if (token is null) return;",
                    "Guard missing token", 11, 11, "Right", "fp-null"),
                new("Blocking", "src/App.cs", "Duplicate finding.", null,
                    "Guard missing token", 11, 11, "Right", "fp-null"),
                new("Nit", "src/App.cs", "Rename local variable.", null,
                    "Minor naming nit", 999, 999, "Right", "fp-nit"),
                new("Warning", "src/App.cs", "Out of hunk warning.", null,
                    "Out of hunk note", 500, 500, "Right", "fp-ooh"),
            ],
            [
                new("thread-own", "Addressed", "Fixed in line 11."),
                new("thread-other", "Addressed", "Looks fixed."),
                new("thread-open", "StillOpen", "Not fixed yet."),
            ]);

        var state2 = await service.RunAiReviewAsync(project, pr, 1, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(agentGateway.LastPermit).IsNotNull();
        await Assert.That(agentGateway.LastPermit!.ReadOnlyFrame).IsTrue();
        await Assert.That(agentGateway.LastPermit.GrantedEffects).IsEqualTo(AgentEffect.ReadRepositoryRevision);
        await Assert.That(agentGateway.LastPermit.AllowsWrite).IsFalse();

        var triageRound = state2.Rounds.Single();
        await Assert.That(triageRound.Stage).IsEqualTo(ReviewRoundStage.Triage);
        await Assert.That(triageRound.Findings.Count).IsEqualTo(3);
        await Assert.That(triageRound.Findings[0].IsSelected).IsTrue();
        await Assert.That(triageRound.Findings[1].IsSelected).IsFalse(); // Nit opt-in
        await Assert.That(triageRound.Findings[2].IsSelected).IsTrue(); // Warning selected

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

        public int PublishCount { get; private set; }

        public ReviewProviderPublishPayload? LastPublishedPayload { get; private set; }

        public Task<ReviewSnapshot> FetchSnapshotAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            string token,
            NativeAccount? currentUser,
            CancellationToken cancellationToken)
        {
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

        public Task<ReviewProviderPublishResult> PublishReviewAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            ReviewProviderPublishPayload payload,
            string token,
            CancellationToken cancellationToken)
        {
            PublishCount++;
            LastPublishedPayload = payload;
            return Task.FromResult(new ReviewProviderPublishResult(
                "rev-100", new Dictionary<string, string?>(StringComparer.Ordinal), []));
        }

        public Task<IReadOnlyDictionary<string, string?>> ResolveThreadsAsync(
            RepositoryIdentity project,
            int pullRequestNumber,
            IReadOnlyList<string> threadIds,
            string token,
            CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<string, string?> dict = threadIds.ToDictionary(id => id, _ => (string?)null, StringComparer.Ordinal);
            return Task.FromResult(dict);
        }
    }

    private sealed class FakeReviewAgentGateway : IAgentExecutionGateway
    {
        public bool InteractiveBusy
        {
            get
            {
                return false;
            }
        }

        public DispatchPermit? LastPermit { get; private set; }

        public TaskReviewPayload? NextPayload { get; set; }

        public Task<AgentRunResult> ExecuteAsync(AgentExecutionRequest request, CancellationToken cancellationToken)
        {
            LastPermit = request.Permit;
            var json = JsonSerializer.Serialize(
                NextPayload ?? new("Approve", "LGTM"),
                AgentReviewJsonContext.Default.TaskReviewPayload);
            return Task.FromResult<AgentRunResult>(new(
                RuntimeKind.Codex,
                "gpt-5",
                "medium",
                "sess-1",
                "run-1",
                AgentRunStatus.Completed,
                IsPartial: false,
                FinalResponse: json,
                ToolCalls: [],
                Diagnostic: null));
        }

        public Task ArchiveSessionAsync(
            RuntimeKind runtime, string sessionId, string workingDirectory, string? profileDirectory,
            CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}