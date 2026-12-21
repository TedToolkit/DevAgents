// -----------------------------------------------------------------------
// <copyright file="IssueIntakeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Issues;

namespace TedToolkit.DevAgents.Tests;

internal sealed class IssueIntakeTests
{
    [Test]
    public async Task EvaluatesAllEnabledNativeConditionsAsync()
    {
        var issue = new NativeIssue(10, 1, "Title", "", new Uri("https://github.com/owner/repo/issues/1"), "open", null,
            [new(12, "renamed"),], [new(20, "a", "000000"), new(21, "b", "000000"),], new(31, 1, "Milestone", "open"),
            DateTimeOffset.UnixEpoch);
        await Assert.That(IssueIntake.Matches(issue, IssueIntakeRule.Default, 12)).IsTrue();
        await Assert.That(IssueIntake.Matches(issue, IssueIntakeRule.Default, 11)).IsFalse();
        var rule = new IssueIntakeRule(AssigneeMode.SpecificAccount, 12, [20, 21,], 31);
        await Assert.That(IssueIntake.Matches(issue, rule, 99)).IsTrue();
        await Assert.That(IssueIntake.Matches(issue, rule with { RequiredLabelIds = [20, 99,], }, 99)).IsFalse();
        await Assert.That(IssueIntake.Matches(issue with { State = "closed", }, rule, 99)).IsFalse();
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