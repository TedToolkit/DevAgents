// -----------------------------------------------------------------------
// <copyright file="IssueRelationshipTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Collections;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Tests;

internal sealed class IssueRelationshipTests
{
    [Test]
    public async Task GroupsVisibleFamiliesWithoutReorderingSiblingsOrNestingDependenciesAsync()
    {
        var root = Observe(1);
        var child = Observe(2, Link(1));
        var sibling = Observe(3, Link(1));
        var nested = Observe(4, Link(2));
        var other = Observe(5, Link(1, "other"));
        var blocked = Observe(6, blocker: Link(1));
        var hierarchy = IssueHierarchy.Create([nested, sibling, blocked, child, root, other,]);
        await Assert.That(string.Join(",", hierarchy.Rows.Select(row => row.Issue.Number))).IsEqualTo("6,1,3,2,4,5");
        await Assert.That(hierarchy.Branches.Values.Count(item => item.Depth > 0)).IsEqualTo(3);
        await Assert.That(hierarchy.Branches[nested.Issue.Url].Depth).IsEqualTo(2);
        await Assert.That(hierarchy.Branches[sibling.Issue.Url].HasChildren).IsFalse();
        await Assert.That(hierarchy.Branches[child.Issue.Url].HasChildren).IsTrue();
        await Assert.That(hierarchy.Branches[nested.Issue.Url].Parent!.Item).IsEqualTo(child);
        var filtered = IssueHierarchy.Create([nested, child,]);
        await Assert.That(filtered.Rows[0]).IsEqualTo(child);
        await Assert.That(filtered.Branches[child.Issue.Url].Parent is not null).IsFalse();
        await Assert.That(filtered.Branches[nested.Issue.Url].Depth).IsEqualTo(1);
    }

    [Test]
    [Arguments(RepositoryPlatform.GitHub)]
    [Arguments(RepositoryPlatform.GitLab)]
    public async Task OnlyGitHubRequiresRelationshipDataInLegacyDetailsAsync(RepositoryPlatform provider)
    {
        var identity = new RepositoryIdentity(provider, new("https://example.org/"), 42);
        var registration = new ProjectRegistration(identity, Guid.NewGuid(), 10, "owner/repo", "main", ".", "origin", null,
            new(AssigneeMode.SpecificAccount, 99, [], null), 300);
        var project = new ProjectObservation(registration, null,
            new(IssueSyncState.Fresh, [], new([], [], []), null, null, null, null), null);
        var model = new ProjectIssuesViewModel(() => null, () => project, () => [], () => [], () => null, _ => { }, _ => { });
        await Assert.That(model.IssueRelationshipsIncomplete).IsFalse();
        var empty = Observe(1);
        model.IssueDetailSource = empty with { Issue = empty.Issue with { Relationships = null, }, };
        await Assert.That(model.IssueRelationshipsIncomplete).IsEqualTo(provider == RepositoryPlatform.GitHub);
        await Assert.That(model.HasIssueRelationships).IsFalse();
        model.IssueDetailSource = empty;
        await Assert.That(model.IssueRelationshipsIncomplete).IsFalse();
        await Assert.That(model.HasIssueRelationships).IsFalse();
        var partial = new NativeIssueRelationships(Link(2), [], [], [], false);
        model.IssueDetailSource = empty with { Issue = empty.Issue with { Relationships = partial, }, };
        await Assert.That(model.IssueRelationshipsIncomplete).IsTrue();
        await Assert.That(model.IssueRelationships.Single().Link).IsEqualTo(Link(2));
    }

    [Test]
    public async Task DeepLevelsKeepTheExactDepthWithoutFurtherIndentationAsync()
    {
        var chain = Enumerable.Range(1, 7).Select(number => Observe(number, number == 1 ? null : Link(number - 1))).ToArray();
        var hierarchy = IssueHierarchy.Create(chain);
        var converter = new IssueIndentConverter();
        object?[] values = [chain[^1].Issue.Url, hierarchy.Branches,];
        var markers = (string[])converter.Convert(values, typeof(string[]), null, CultureInfo.InvariantCulture);
        await Assert.That(markers is ["", "", "", "", "6"]).IsTrue();
    }

    [Test]
    public async Task CyclesPreserveEachVisibleRowOnceAsync()
    {
        var hierarchy = IssueHierarchy.Create([Observe(1, Link(2)), Observe(2, Link(1)), Observe(3, Link(3)),]);
        await Assert.That(hierarchy.Rows.Count).IsEqualTo(3);
        await Assert.That(hierarchy.Rows.Select(item => item.Issue.Id).Distinct().Count()).IsEqualTo(3);
    }

    [Test]
    public async Task RelationshipOnlyRefreshUpdatesRowsWithoutChangingPreparationIdentityAsync()
    {
        var original = Observe(2);
        var updated = Observe(2, Link(1));
        await Assert.That(updated.Reference).IsEqualTo(original.Reference);
        var rows = new AvaloniaList<ObservedIssue>() { original, };
        await Assert.That(ProjectPageViewModel.ReconcileIssueRows(rows, [updated,])).IsTrue();
        await Assert.That(rows[0].Issue.Relationships!.Parent).IsEqualTo(Link(1));
        await Assert.That(ProjectPageViewModel.ReconcileIssueRows(rows, [Observe(2, Link(1)),])).IsFalse();
        var legacy = original with { Issue = original.Issue with { Relationships = null, }, };
        await Assert.That(ProjectPageViewModel.ReconcileIssueRows(rows, [legacy,])).IsTrue();
        await Assert.That(IssueRelationshipRow.Create(rows[0].Issue).Count).IsEqualTo(0);
    }

    private static ObservedIssue Observe(int number, NativeIssueLink? parent = null, NativeIssueLink? blocker = null)
    {
        var native = new NativeIssue(number, number, "Title", null, Link(number).Url, "open", null, [], [], null, DateTimeOffset.UnixEpoch)
        { Relationships = new(parent, [], blocker is null ? [] : [blocker,], [], true), };
        return new(native, IssueIntake.Revision(native), true);
    }

    private static NativeIssueLink Link(int number, string repository = "repo")
    {
        return new($"org/{repository}", number, "Title", "open", new($"https://github.com/org/{repository}/issues/{number}"));
    }
}