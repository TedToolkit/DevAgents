// -----------------------------------------------------------------------
// <copyright file="ReviewSyncAndCacheTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Workspaces;

using NGitLab.Models;

namespace DevAgents.Tests;

internal sealed class ReviewSyncAndCacheTests
{
    [Test]
    public async Task MapsGitLabMergeRequestWithReviewersDraftBranchesAndLabelsAsync()
    {
        var labelMap = new Dictionary<string, Label>(StringComparer.Ordinal);
        labelMap["bug"] = new() { Id = 10, Name = "bug", Color = "#d73a4a", };
        string[] labels = ["bug", "unmapped",];
        var mergeRequest = new MergeRequest()
        {
            Id = 500,
            Iid = 17,
            Title = "Draft: Improve MR sync",
            Description = "Details",
            WebUrl = "https://gitlab.example.com/team/repo/-/merge_requests/17",
            State = "opened",
            SourceBranch = "feat/mr",
            TargetBranch = "development",
            Sha = "abcdef123456",
            Draft = true,
            Author = new() { Id = 1, Username = "carol", Name = "Carol", },
            Reviewers = new User[] { new() { Id = 2, Username = "alice", Name = "Alice", }, },
            Assignees = new User[] { new() { Id = 3, Username = "bob", Name = "Bob", }, },
            Labels = labels,
            CreatedAt = new(2026, 2, 1, 10, 0, 0, DateTimeKind.Utc),
            UpdatedAt = new(2026, 2, 2, 12, 0, 0, DateTimeKind.Utc),
        };

        var mapped = GitLabProjectProvider.Map(mergeRequest, labelMap);
        await Assert.That(mapped.Id).IsEqualTo(500);
        await Assert.That(mapped.Number).IsEqualTo(17);
        await Assert.That(mapped.IsOpen).IsTrue();
        await Assert.That(mapped.IsDraft).IsTrue();
        await Assert.That(mapped.SourceBranch).IsEqualTo("feat/mr");
        await Assert.That(mapped.TargetBranch).IsEqualTo("development");
        await Assert.That(mapped.HeadSha).IsEqualTo("abcdef123456");
        await Assert.That(mapped.Author?.Login).IsEqualTo("carol");
        await Assert.That(mapped.Reviewers.Single().Login).IsEqualTo("alice");
        await Assert.That(mapped.Assignees.Single().Login).IsEqualTo("bob");
        await Assert.That(mapped.Labels.Count).IsEqualTo(2);
        await Assert.That(mapped.Labels[0].Color).IsEqualTo("d73a4a");
        await Assert.That(mapped.Labels[1].Color).IsEqualTo("");
    }

    [Test]
    public async Task CacheStoreRoundTripsReviewObservationAndReadsLegacyCacheWithoutReviewsAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var project = fixture.Service.State.Projects.Single().Registration;
        var credentialId = Guid.NewGuid();
        var pr = new NativePullRequest(
            11, 5, "Cached PR", "Body", new("https://github.com/owner/repo/pull/5"), "open",
            "feat/cache", "main", "sha5", false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow);
        var reviews = new ReviewObservation(
            IssueSyncState.Fresh, [new(pr, "rev5"),], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null);
        var issues = new IssueObservation(
            IssueSyncState.Fresh, [], new([], [], []), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null);
        using var store = new WorkspaceCacheStore(Path.Combine(fixture.Root, "cache"));

        var observation = new CachedProjectObservation(project.Identity, null, issues, null, credentialId) { Reviews = reviews, };
        await store.WriteAsync(fixture.Checkout, project, credentialId, observation, CancellationToken.None).ConfigureAwait(false);
        var loaded = await store.ReadAsync(fixture.Checkout, project, credentialId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(loaded?.Reviews?.Reviews.Single().PullRequest.Number).IsEqualTo(5);

        // Legacy observation.json without a "reviews" property must still deserialize cleanly.
        var path = Path.Combine(fixture.Checkout, ".devagents", "issues", "observation.json");
        var raw = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(raw);
        await Assert.That(doc.RootElement.GetProperty("observation").TryGetProperty("reviews", out _)).IsTrue();

        var legacy = new CachedProjectObservation(project.Identity, null, issues, null, credentialId);
        await store.WriteAsync(fixture.Checkout, project, credentialId, legacy, CancellationToken.None).ConfigureAwait(false);
        var retained = await store.ReadAsync(fixture.Checkout, project, credentialId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(retained?.Reviews?.Reviews.Single().PullRequest.Number).IsEqualTo(5);
    }

    [Test]
    public async Task ScopeSettingsDefaultsAndInheritsDefaultReviewQueryAsync()
    {
        using var fixture = new WorkspaceFixture();
        await fixture.RegisterAsync().ConfigureAwait(false);
        var root = fixture.Service.State.Root!;
        var project = fixture.Service.State.Projects.Single().Registration;
        var projectScope = new WorkspaceSettingsScope(root, project.Identity.Provider, "github.com", "owner",
            project.ProjectStateId, project.Identity);

        var initial = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(initial.Effective.DefaultReviewQuery).IsEqualTo(WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY);

        await fixture.Service.UpdateScopeSettingsAsync(new(root), new(DefaultReviewQuery: ""), CancellationToken.None)
            .ConfigureAwait(false);
        var inherited = await fixture.Service.ReadScopeSettingsAsync(projectScope, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(inherited.Effective.DefaultReviewQuery).IsEqualTo("");
    }

    [Test]
    public async Task RefreshSyncsPullRequestsAndIsolatesPullRequestErrorsFromIssuesAsync()
    {
        using var fixture = new WorkspaceFixture();
        fixture.PullRequests =
        [
            new(101, 8, "Open PR", "Body", new("https://github.com/owner/repo/pull/8"), "open",
                "feat/reviews", "main", "sha8", false, [new(7, "owner"),], [], [], null, DateTimeOffset.UtcNow),
        ];
        await fixture.RegisterAsync().ConfigureAwait(false);
        var synced = fixture.Service.State.Projects.Single();
        await Assert.That(synced.Reviews?.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(synced.Reviews?.Reviews.Single().PullRequest.Number).IsEqualTo(8);

        fixture.PullRequestFailure = new("PR read blocked.", false, false);
        await fixture.Service.RefreshAsync(synced.Registration.Identity, CancellationToken.None).ConfigureAwait(false);
        var afterFailure = fixture.Service.State.Projects.Single();
        await Assert.That(afterFailure.Issues.State).IsEqualTo(IssueSyncState.Fresh);
        await Assert.That(afterFailure.Reviews?.State).IsEqualTo(IssueSyncState.Unavailable);
        await Assert.That(afterFailure.Reviews?.Diagnostic).IsEqualTo("PR read blocked.");
    }
}