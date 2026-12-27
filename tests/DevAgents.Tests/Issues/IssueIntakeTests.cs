// -----------------------------------------------------------------------
// <copyright file="IssueIntakeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Tests;

internal sealed class IssueIntakeTests
{
    [Test]
    public async Task AllOpenIssuesRemainAvailableDespiteLegacyIntakeRulesAsync()
    {
        var issue = new NativeIssue(10, 1, "Title", "", new Uri("https://github.com/owner/repo/issues/1"), "open", null,
            [new(12, "renamed"),], [new(20, "a", "000000"), new(21, "b", "000000"),], new(31, 1, "Milestone", "open"),
            DateTimeOffset.UnixEpoch);
        var identity = new RepositoryIdentity(RepositoryPlatform.GitHub, new("https://api.github.com/"), 42);
        var project = new ProjectRegistration(identity, Guid.NewGuid(), 10, "owner/repo", "main", ".", "origin", null,
            new(AssigneeMode.SpecificAccount, 99, [99,], 99), 300);
        var observed = IssueIntake.Observe(
            [issue with { Assignees = [], }, issue with { Id = 11, Number = 2, State = "closed", },], project);
        await Assert.That(observed.Single(item => item.Issue.IsOpen).IsCandidate).IsTrue();
        await Assert.That(observed.Single(item => !item.Issue.IsOpen).IsCandidate).IsFalse();
    }

    [Test]
    public async Task RevisionIgnoresOrderingButIncludesExactBodyAsync()
    {
        var issue = new NativeIssue(10, 1, "Title", null, new Uri("https://github.com/owner/repo/issues/1"), "open", null,
            [new(12, "a"), new(11, "b"),], [], null, DateTimeOffset.UnixEpoch);
        var revision = IssueIntake.Revision(issue);
        var reordered = issue with { Assignees = [new(11, "b"), new(12, "a"),], };
        await Assert.That(IssueIntake.Revision(reordered)).IsEqualTo(revision);
        await Assert.That(IssueIntake.Revision(issue with { Body = "", })).IsNotEqualTo(revision);
    }
}