// -----------------------------------------------------------------------
// <copyright file="ReviewSearchTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class ReviewSearchTests
{
    [Test]
    public async Task DefaultsToReviewerAtMeAndResolvesPerProjectLoginAsync()
    {
        await Assert.That(ReviewQuery.DEFAULT_QUERY).IsEqualTo("reviewer:@me ");

        var first = new NativePullRequest(
            1, 10, "First PR", "Body", new("https://github.com/group/one/pull/10"), "open",
            "feat/a", "development", "sha1", false,
            [new(1, "alice"),], [new(2, "bob"),], [new(3, "bug", "d73a4a"),], null, DateTimeOffset.UnixEpoch, new(4, "carol"));
        var second = first with
        {
            Id = 2,
            Number = 20,
            Title = "Second MR",
            Url = new("https://gitlab.example.com/group/two/-/merge_requests/20"),
            Reviewers = [new(5, "gitlab-me"),],
        };
        ObservedReview[] reviews = [new(first, "r1"), new(second, "r2"),];

        await Assert.That(ReviewQuery.Search.Apply(reviews, [], ReviewQuery.DEFAULT_QUERY, "alice").Single().PullRequest.Id).IsEqualTo(1);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], ReviewQuery.DEFAULT_QUERY, null,
            projectLogin: item => item.PullRequest.Id == 2 ? "gitlab-me" : "other").Single().PullRequest.Id).IsEqualTo(2);
    }

    [Test]
    public async Task FiltersByBranchesDraftStatePresenceNegationAndSortAsync()
    {
        var draft = new NativePullRequest(
            1, 1, "WIP: Refactor parser", "Details", new("https://github.com/owner/repo/pull/1"), "open",
            "feat/parser", "development", "sha1", true,
            [new(1, "alice"),], [], [new(2, "enhancement", "a2eeef"),], new(3, 1, "v1.0", "open"),
            DateTimeOffset.UnixEpoch.AddDays(5), new(4, "bob"))
        { CreatedAt = DateTimeOffset.UnixEpoch.AddDays(1), };
        var ready = draft with
        {
            Id = 2,
            Number = 2,
            Title = "Fix bug",
            SourceBranch = "fix/bug",
            TargetBranch = "main",
            IsDraft = false,
            Reviewers = [],
            Labels = [],
            Milestone = null,
            Author = null,
            UpdatedAt = DateTimeOffset.UnixEpoch.AddDays(2),
            CreatedAt = DateTimeOffset.UnixEpoch.AddDays(2),
        };
        ObservedReview[] reviews = [new(draft, "r1"), new(ready, "r2"),];

        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "base:development head:feat/parser is:draft", null).Single().PullRequest.Id)
            .IsEqualTo(1);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "is:ready draft:false", null).Single().PullRequest.Id)
            .IsEqualTo(2);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "no:reviewer -base:development", null).Single().PullRequest.Id)
            .IsEqualTo(2);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "reviewer:*", null).Single().PullRequest.Id).IsEqualTo(1);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [new(1, 1, 1, draft.Url, ["sha1",]),], "!1", null).Single().PullRequest.Id)
            .IsEqualTo(1);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "sort:updated-asc", null)[0].PullRequest.Id).IsEqualTo(2);
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "sort:created-asc", null)[0].PullRequest.Id).IsEqualTo(1);
    }

    [Test]
    public async Task GeneratesOptionsChipsSuggestionsAndTogglesWithoutDuplicatesAsync()
    {
        var pr = new NativePullRequest(
            1, 42, "Add reviews", null, new("https://github.com/owner/repo/pull/42"), "open",
            "feat/reviews", "development", "sha", false,
            [new(1, "alice"),], [new(2, "bob"),], [new(3, "enhancement", "a2eeef"),], null, DateTimeOffset.UnixEpoch, new(4, "carol"));
        var observation = new ReviewObservation(IssueSyncState.Fresh, [new(pr, "rev"),], null, DateTimeOffset.UnixEpoch, null, null);
        var options = ReviewQuery.Options(observation);

        var chips = ReviewQuery.Engine.Chips("reviewer:@me base:development", options);
        await Assert.That(chips.Count).IsEqualTo(2);

        var toggled = ReviewQuery.Engine.Toggle("reviewer:@me ", new("base", "development"));
        await Assert.That(toggled).IsEqualTo("reviewer:@me base:development ");
        await Assert.That(ReviewQuery.Engine.Toggle(toggled, new("base", "development"))).IsEqualTo("reviewer:@me");

        var suggested = ReviewQuery.Engine.Suggest("rev", 3, options);
        await Assert.That(suggested.Any(item => item.Option.Qualifier == "reviewer")).IsTrue();
    }
}