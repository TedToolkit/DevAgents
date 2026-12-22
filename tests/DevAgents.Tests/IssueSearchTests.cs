// -----------------------------------------------------------------------
// <copyright file="IssueSearchTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class IssueSearchTests
{
    [Test]
    public async Task CombinesTextLabelsTypesAndAccountQualifiersAsync()
    {
        var issue = new NativeIssue(91, 8, "Fix shared pipeline", "Build details", new("https://github.com/owner/repo/issues/8"),
            "open", null, [new(7, "owner"),], [new(1, "help wanted", "123456"),], null, DateTimeOffset.UnixEpoch, new(8, "reporter"))
        { IssueType = "Bug", };
        var closed = issue with { Id = 92, Number = 9, State = "closed", IssueType = "Task", Assignees = [], };
        ObservedIssue[] issues = [new(issue, "first", false), new(closed, "second", false),];

        await Assert.That(IssueSearch.Apply(issues, [], "", "owner").Count).IsEqualTo(2);
        await Assert.That(IssueSearch.Apply(issues, [], "   ", "owner").Count).IsEqualTo(2);
        var matching = IssueSearch.Apply(issues, [], "label:\"help wanted\" type:Bug assignee:@me \"shared pipeline\"", "owner");
        await Assert.That(matching.Single().Issue.Number).IsEqualTo(8);
        await Assert.That(IssueSearch.Apply(issues, [], "no:assignee -type:Bug", "owner").Single().Issue.Number)
            .IsEqualTo(9);
        await Assert.That(IssueSearch.Apply(issues, [], "#8", "owner").Single().Issue.Number).IsEqualTo(8);
        await Assert.That(IssueSearch.Apply(issues, [], "sort:created-asc", "owner")[0].Issue.Number).IsEqualTo(8);
    }

    [Test]
    public async Task QueryEditorCompletesAndTogglesLocalFiltersAsync()
    {
        IssueQueryOption[] options = [new("label", "help wanted", "123456"), new("author", "reporter"),];
        const string incomplete = "author:reporter lab";
        var qualifier = IssueQuery.Suggest(incomplete, incomplete.Length, options).Single();
        await Assert.That(qualifier.Query).IsEqualTo("author:reporter label:");
        await Assert.That(IssueQuery.Suggest("is:", 3, options)).IsEmpty();
        await Assert.That(IssueQuery.Suggest("state:", 6, options)).IsEmpty();
        const string draft = "label:\"help wanted\" search words ";
        var committed = IssueQuery.Chips(draft, options, false);
        await Assert.That(committed.Count).IsEqualTo(1);
        await Assert.That(IssueQuery.Draft(draft, committed)).IsEqualTo("search words ");
        await Assert.That(IssueQuery.Compose(committed, IssueQuery.Draft(draft, committed))).IsEqualTo(draft);
        await Assert.That(IssueQuery.RemoveObsoleteTerms("label:bug state:open is:issue", true)).IsEqualTo("label:bug ");
        const string query = "label:he sort:updated-desc";
        var suggestion = IssueQuery.Suggest(query, 8, options).Single();
        await Assert.That(suggestion.Query).IsEqualTo("label:\"help wanted\" sort:updated-desc");
        var withAuthor = IssueQuery.Toggle(suggestion.Query, options[1]);
        var chips = IssueQuery.Chips(withAuthor, options);
        await Assert.That(chips[0].Color).IsEqualTo("123456");
        await Assert.That(IssueQuery.Remove(withAuthor, chips[0].Token)).IsEqualTo("sort:updated-desc author:reporter");
        await Assert.That(IssueQuery.Toggle(withAuthor, options[1])).IsEqualTo(suggestion.Query);
    }

    [Test]
    public async Task UsesNativeLabelColorAndReadableForegroundAsync()
    {
        var converter = new IssueLabelBrushConverter();
        var background = (ISolidColorBrush)converter.Convert("123456", typeof(IBrush), null, CultureInfo.InvariantCulture);
        var darkForeground = (ISolidColorBrush)converter.Convert("#123456", typeof(IBrush), "Foreground", CultureInfo.InvariantCulture);
        var lightForeground = (ISolidColorBrush)converter.Convert("ffffff", typeof(IBrush), "Foreground", CultureInfo.InvariantCulture);
        await Assert.That(background.Color).IsEqualTo(Color.Parse("#123456"));
        await Assert.That(darkForeground.Color).IsEqualTo(Colors.White);
        await Assert.That(lightForeground.Color).IsEqualTo(Colors.Black);
    }
}