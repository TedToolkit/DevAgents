// -----------------------------------------------------------------------
// <copyright file="ReviewBranchUrlTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class ReviewBranchUrlTests
{
    [Test]
    public async Task BuildHandlesGitHubSameRepoAndForkBranchesAsync()
    {
        var sameRepo = CreatePullRequest(
            "https://github.com/owner/repo/pull/11",
            "feat/a#1",
            "development");
        var forkRepo = sameRepo with
        {
            SourceRepositoryUrl = new("https://github.com/contributor/repo"),
        };

        await Assert.That(ReviewBranchUrl.Build(sameRepo, null, isSourceBranch: true))
            .IsEqualTo(new Uri("https://github.com/owner/repo/tree/feat/a%231"));
        await Assert.That(ReviewBranchUrl.Build(sameRepo, null, isSourceBranch: false))
            .IsEqualTo(new Uri("https://github.com/owner/repo/tree/development"));
        await Assert.That(ReviewBranchUrl.Build(forkRepo, null, isSourceBranch: true))
            .IsEqualTo(new Uri("https://github.com/contributor/repo/tree/feat/a%231"));
        await Assert.That(ReviewBranchUrl.Build(forkRepo, null, isSourceBranch: false))
            .IsEqualTo(new Uri("https://github.com/owner/repo/tree/development"));
    }

    [Test]
    public async Task BuildHandlesGitLabMergeRequestAndEmptyBranchesAsync()
    {
        var gitlab = CreatePullRequest(
            "https://gitlab.example.com/group/sub/repo/-/merge_requests/25",
            "feat/mr-branch",
            "main") with
        {
            SourceRepositoryUrl = new("https://gitlab.example.com/fork-user/repo"),
        };
        var emptySource = gitlab with { SourceBranch = "", };

        await Assert.That(ReviewBranchUrl.Build(gitlab, null, isSourceBranch: true))
            .IsEqualTo(new Uri("https://gitlab.example.com/fork-user/repo/-/tree/feat/mr-branch"));
        await Assert.That(ReviewBranchUrl.Build(gitlab, null, isSourceBranch: false))
            .IsEqualTo(new Uri("https://gitlab.example.com/group/sub/repo/-/tree/main"));
        await Assert.That(ReviewBranchUrl.Build(emptySource, null, isSourceBranch: true)).IsNull();
        await Assert.That(ReviewBranchUrl.Build(null, null, isSourceBranch: false)).IsNull();
    }

    private static NativePullRequest CreatePullRequest(string url, string sourceBranch, string targetBranch)
    {
        return new(
            1,
            11,
            "Title",
            null,
            new(url),
            "open",
            sourceBranch,
            targetBranch,
            "sha11",
            false,
            [],
            [],
            [],
            null,
            DateTimeOffset.UtcNow);
    }
}