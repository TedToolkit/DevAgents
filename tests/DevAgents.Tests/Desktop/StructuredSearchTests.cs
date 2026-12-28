// -----------------------------------------------------------------------
// <copyright file="StructuredSearchTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Tests;

internal sealed class StructuredSearchTests
{
    [Test]
    [Arguments("sort:created-asc", "3,1,2")]
    [Arguments("sort:created-desc", "2,1,3")]
    [Arguments("sort:updated-desc sort:updated-asc", "1,2,3")]
    [Arguments("created:invalid state:closed author: sort:updated-desc", "3,2,1")]
    [Arguments("project:a project:b -project:b", "1")]
    [Arguments("project:a \"-project\":b", "2,1")]
    [Arguments("author:@me label:bug,task -assignee:*", "2,1")]
    [Arguments("no:label -author:@me", "3")]
    public async Task IssuesAndReviewsShareFilterAndOrderingRulesAsync(string query, string expected)
    {
        var issues = new List<ObservedIssue>();
        var reviews = new List<ObservedReview>();
        foreach (var number in new[] { 2, 3, 1, })
        {
            var timestamp = DateTimeOffset.UnixEpoch;
            DateTimeOffset? created = number == 3 ? null : timestamp;
            NativeLabel[] labels = number == 3 ? [] : [new(1, number == 1 ? "Bug" : "task", "123456"),];
            var author = new NativeAccount(number, "owner" + number);
            var url = new Uri($"https://example.org/repo/{number}");
            issues.Add(new(new NativeIssue(number, number, "Title", null, url, "open", null, [], labels, null,
                timestamp, author)
            { CreatedAt = created, }, "revision", true));
            reviews.Add(new(new NativePullRequest(number, number, "Title", null, url, "open", "feature", "main",
                null, false, [], [], labels, null, timestamp, author)
            { CreatedAt = created, }, "revision"));
        }

        static string? Login(int number)
        {
            return number == 3 ? null : "owner" + number;
        }

        var issueRows = IssueQuery.Search.Apply(issues, [], query, "owner3", row => "abc"[row.Issue.Number - 1].ToString(),
            row => Login(row.Issue.Number));
        var reviewRows = ReviewQuery.Search.Apply(reviews, [], query, "owner3", row => "abc"[row.PullRequest.Number - 1].ToString(),
            row => Login(row.PullRequest.Number));

        await Assert.That(string.Join(",", issueRows.Select(row => row.Issue.Number))).IsEqualTo(expected);
        await Assert.That(string.Join(",", reviewRows.Select(row => row.PullRequest.Number))).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CachedSelectionOrInvalidationSupersedesPendingOptionsAsync(bool invalidate)
    {
        using var release = new ManualResetEventSlim();
        var cache = new ProjectPageViewModel.QueryOptionCache<string>(value =>
        {
            if (value == "pending" && !release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException();
            }

            return [new("label", value ?? "empty"),];
        });
        var published = new List<string>();
        void Apply(IReadOnlyList<QueryOption> options)
        {
            published.Add(options.Single().Value);
        }

        cache.Update("first", 1, Apply, CancellationToken.None);
        cache.Update("pending", 128, Apply, CancellationToken.None);
        var pending = cache.Work;
        if (invalidate)
        {
            cache.Invalidate();
        }
        else
        {
            cache.Update("first", 1, Apply, CancellationToken.None);
        }

        release.Set();
        await pending.ConfigureAwait(false);
        await Assert.That(cache.Value.Single().Value).IsEqualTo(invalidate ? "empty" : "first");
        await Assert.That(string.Join(",", published)).IsEqualTo(invalidate ? "first" : "first,first");
    }

    [Test]
    public async Task RefreshKeepsDraftTextAndUpdatesOnlyCommittedChipsAsync()
    {
        const string query = "label:bug author:alice";
        foreach (var engine in new[] { IssueQuery.Engine, ReviewQuery.Engine, })
        {
            var committed = engine.Chips(query, [], false);
            var refreshed = engine.RefreshChips(query, [new("label", "bug", "abcdef"), new("author", "alice"),], committed);

            await Assert.That(refreshed.Single().Color).IsEqualTo("abcdef");
            await Assert.That(StructuredQueryEngine.Draft(query, refreshed)).IsEqualTo("author:alice");
        }
    }

    [Test]
    public async Task QueryEnginesKeepTheirOwnQualifiersAndDefaultOptionsAsync()
    {
        await Assert.That(IssueQuery.Engine.Normalize("is:draft state:open field.Size:3", true)).IsEqualTo("field.Size:3");
        await Assert.That(ReviewQuery.Engine.Normalize("state:open is:draft", true)).IsEqualTo("is:draft");
        await Assert.That(ReviewQuery.Engine.Chips("field.Size:3", [])).IsEmpty();
        await Assert.That(IssueQuery.Options(null).Any(option => option.Qualifier == "reviewer")).IsFalse();
        await Assert.That(ReviewQuery.Options(null).Any(option => option.Term == "reviewer:@me")).IsTrue();
    }

    [Test]
    public async Task ReferencesUseUrlAndNativeIdAndPreserveDistinctNumberSyntaxAsync()
    {
        var url = new Uri("https://example.org/a/42");
        var other = new Uri("https://example.org/b/42");
        var issue = new NativeIssue(7, 42, "Title", null, url, "open", null, [], [], null, DateTimeOffset.UnixEpoch);
        var pr = new NativePullRequest(7, 42, "Title", null, url, "open", "feature", "main", null, false,
            [], [], [], null, DateTimeOffset.UnixEpoch);
        ObservedIssue[] issues = [new(issue, "r", true), new(issue with { Url = other, }, "r", true),];
        ObservedReview[] reviews = [new(pr, "r"), new(pr with { Url = other, }, "r"),];
        ManagedIssue[] managedIssues = [new(9, [issues[0],], []), new(10, [issues[0],], []),];
        ManagedReview[] managedReviews = [new(9, 7, 42, url, ["r",]), new(10, 7, 42, url, ["r",]),];

        await Assert.That(IssueQuery.Search.Apply(issues, managedIssues, "#9", null).Single().Issue.Url).IsEqualTo(url);
        await Assert.That(ReviewQuery.Search.Apply(reviews, managedReviews, "!9", null).Single().PullRequest.Url).IsEqualTo(url);
        await Assert.That(IssueQuery.Search.Apply(issues, managedIssues, "#10", null)).IsEmpty();
        await Assert.That(ReviewQuery.Search.Apply(reviews, managedReviews, "!10", null)).IsEmpty();
        await Assert.That(IssueQuery.Search.Apply(issues, [], "#042", null)).IsEmpty();
        await Assert.That(ReviewQuery.Search.Apply(reviews, [], "!042", null).Count).IsEqualTo(2);
    }
}