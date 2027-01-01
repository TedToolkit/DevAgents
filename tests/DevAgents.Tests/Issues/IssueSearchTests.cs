// -----------------------------------------------------------------------
// <copyright file="IssueSearchTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    public async Task ProjectPathFiltersSelectMultipleOwningProjectsAsync()
    {
        var first = new NativeIssue(1, 1, "First", null, new("https://github.com/group/one/issues/1"),
            "open", null, [], [], null, DateTimeOffset.UnixEpoch);
        var second = first with { Id = 2, Title = "Second", Url = new("https://github.com/group/two/issues/1"), };
        ObservedIssue[] issues = [new(first, "first", false), new(second, "second", false),];
        string ProjectPath(ObservedIssue issue)
        {
            return issue.Issue.Id == 1 ? "group/one" : "group/two";
        }

        await Assert.That(IssueQuery.Search.Apply(issues, [], "project:group/two", null, ProjectPath).Single().Issue.Id).IsEqualTo(2);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "project:group/one project:group/two", null, ProjectPath).Count).IsEqualTo(2);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "project:group/one project:group/two -project:group/one", null, ProjectPath)
            .Single().Issue.Id).IsEqualTo(2);
        var option = new QueryOption("project", "group/two", DisplayOverride: "two", FullName: "group/two");
        var chip = IssueQuery.Engine.Chips("project:group/two", [option,]).Single();
        await Assert.That(option.DisplayValue).IsEqualTo("two");
        await Assert.That(option.Tooltip).IsEqualTo("group/two");
        await Assert.That(chip.DisplayValue).IsEqualTo("two");
        await Assert.That(chip.Value).IsEqualTo("group/two");
        await Assert.That(chip.Tooltip).IsEqualTo("group/two");
    }

    [Test]
    public async Task FiltersPopulatedAndEmptyValuesAcrossIssueMetadataAsync()
    {
        var populated = new NativeIssue(1, 1, "Populated", null, new("https://github.com/group/project/issues/1"),
            "open", null, [new(7, "owner"),], [new(8, "bug", "123456"),], new(9, 1, "Release", "open"),
            DateTimeOffset.UnixEpoch, new(10, "author"))
        { IssueType = "Bug", Fields = [new(11, "Priority", "text", "High"),], };
        var empty = populated with
        {
            Id = 2,
            Number = 2,
            Assignees = [],
            Labels = [],
            Milestone = null,
            Author = null,
            IssueType = null,
            Fields = [new(11, "Priority", "text", ""),],
        };
        ObservedIssue[] issues = [new(populated, "first", false), new(empty, "second", false),];
        var options = IssueQuery.Options(new(IssueSyncState.Fresh, issues, new([], [], []), null, null, null, null));
        foreach (var qualifier in new[] { "author", "assignee", "label", "milestone", "type", "field.Priority", })
        {
            var any = options.Single(option => option.Qualifier == qualifier && option.IsAny);
            var none = options.Single(option => option.Qualifier == "no" && option.Value == qualifier);
            await Assert.That(IssueQuery.Search.Apply(issues, [], any.Term, null).Single().Issue.Id).IsEqualTo(1);
            await Assert.That(IssueQuery.Search.Apply(issues, [], none.Term, null).Single().Issue.Id).IsEqualTo(2);
            await Assert.That(IssueQuery.Engine.Toggle(any.Term, none)).IsEqualTo(none.Term + " ");
            await Assert.That(IssueQuery.Engine.Toggle(none.Term, any)).IsEqualTo(any.Term + " ");
        }

        await Assert.That(IssueQuery.Engine.Toggle("no:label assignee:*", new QueryOption("assignee", "owner")))
            .IsEqualTo("no:label assignee:owner ");
        await Assert.That(IssueQuery.Engine.Toggle("label:bug", options.Single(option => option.Qualifier == "label" && option.IsAny)))
            .IsEqualTo("label:* ");
    }

    [Test]
    public async Task CombinesTextLabelsTypesAndAccountQualifiersAsync()
    {
        var issue = new NativeIssue(91, 8, "Fix shared pipeline", "Build details", new("https://github.com/owner/repo/issues/8"),
            "open", null, [new(7, "owner"),], [new(1, "help wanted", "123456"),], null, DateTimeOffset.UnixEpoch, new(8, "reporter"))
        { IssueType = "Bug", };
        var closed = issue with { Id = 92, Number = 9, State = "closed", IssueType = "Task", Assignees = [], };
        ObservedIssue[] issues = [new(issue, "first", false), new(closed, "second", false),];

        await Assert.That(IssueQuery.Search.Apply(issues, [], "", "owner").Count).IsEqualTo(2);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "   ", "owner").Count).IsEqualTo(2);
        var matching = IssueQuery.Search.Apply(issues, [], "label:\"help wanted\" type:Bug assignee:@me \"shared pipeline\"", "owner");
        await Assert.That(matching.Single().Issue.Number).IsEqualTo(8);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "assignee:@me", "owner", projectLogin: _ => null)).IsEmpty();
        await Assert.That(IssueQuery.Search.Apply(issues, [], "no:assignee -type:Bug", "owner").Single().Issue.Number)
            .IsEqualTo(9);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "#8", "owner").Single().Issue.Number).IsEqualTo(8);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "sort:created-asc", "owner")[0].Issue.Number).IsEqualTo(8);
    }

    [Test]
    public async Task QueryEditorCompletesAndTogglesLocalFiltersAsync()
    {
        QueryOption[] options = [new("label", "help wanted", "123456"), new("author", "reporter"),];
        const string incomplete = "author:reporter lab";
        var qualifier = IssueQuery.Engine.Suggest(incomplete, incomplete.Length, options).Single();
        await Assert.That(qualifier.Query).IsEqualTo("author:reporter label:");
        await Assert.That(IssueQuery.Engine.Suggest("is:", 3, options)).IsEmpty();
        await Assert.That(IssueQuery.Engine.Suggest("state:", 6, options)).IsEmpty();
        const string draft = "label:\"help wanted\" search words ";
        var committed = IssueQuery.Engine.Chips(draft, options, false);
        await Assert.That(committed.Count).IsEqualTo(1);
        await Assert.That(StructuredQueryEngine.Draft(draft, committed)).IsEqualTo("search words ");
        await Assert.That(StructuredQueryEngine.Compose(committed, StructuredQueryEngine.Draft(draft, committed))).IsEqualTo(draft);
        await Assert.That(IssueQuery.Engine.RemoveObsoleteTerms("label:bug state:open is:issue", true)).IsEqualTo("label:bug ");
        const string query = "label:he sort:updated-desc";
        var suggestion = IssueQuery.Engine.Suggest(query, 8, options).Single();
        await Assert.That(suggestion.Query).IsEqualTo("label:\"help wanted\" sort:updated-desc");
        var withAuthor = IssueQuery.Engine.Toggle(suggestion.Query, options[1]);
        var chips = IssueQuery.Engine.Chips(withAuthor, options);
        await Assert.That(chips[0].Color).IsEqualTo("123456");
        await Assert.That(StructuredQueryEngine.Remove(withAuthor, chips[0].Token)).IsEqualTo("sort:updated-desc author:reporter");
        await Assert.That(IssueQuery.Engine.Toggle(withAuthor, options[1])).IsEqualTo(suggestion.Query);
    }

    [Test]
    public async Task SearchesNativeFieldsAndLocalCalendarDatesWithNoProviderRequestsAsync()
    {
        var created = new DateTimeOffset(new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Local));
        var updated = created.AddDays(4);
        var native = new NativeIssue(91, 1, "First", null, new("https://github.com/owner/repo/issues/1"),
            "open", null, [], [], null, updated)
        {
            CreatedAt = created,
            Fields =
            [
                new(21, "Priority", "single_select", "Medium", "yellow"),
                new(22, "Effort", "single_select", "High", "red"),
                new(23, "Target date", "date", "2026-02-10"),
                new(24, "Points", "number", "5.5"),
                new(25, "Note", "text", "Review \"API\", please"),
            ],
        };
        var second = native with { Id = 92, Number = 2, CreatedAt = null, Fields = null, };
        ObservedIssue[] issues = [new(native, "first", true), new(second, "second", true),];
        var options = IssueQuery.Options(new(IssueSyncState.Fresh, issues, new([], [], []), null, null, null, null));

        await Assert.That(IssueQuery.Search.Apply(issues, [], "priority:medium field.effort:high", null).Single().Issue.Id).IsEqualTo(91);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.priority:high,medium", null).Single().Issue.Id).IsEqualTo(91);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "no:priority", null).Single().Issue.Id).IsEqualTo(92);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "created:2026-01-10 updated:>=2026-01-14", null).Single().Issue.Id)
            .IsEqualTo(91);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "created:2026-01-01..2026-01-31", null).Count).IsEqualTo(1);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.\"Target date\":>=2026-02-01 field.points:>5", null).Single().Issue.Id)
            .IsEqualTo(91);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.points:<=5", null)).IsEmpty();
        var priority = options.Single(option => option.Qualifier == "field.Priority" && option.Value == "Medium");
        await Assert.That(IssueQuery.Engine.Chips("priority:medium", options).Single().Color).IsEqualTo("yellow");
        await Assert.That(IssueQuery.Engine.Toggle("priority:medium", priority)).IsEqualTo("");
        const string prefix = "field.Tar";
        await Assert.That(IssueQuery.Engine.Suggest(prefix, prefix.Length, options).Single().Query).IsEqualTo("field.\"Target date\":");
        var note = options.Single(option => option.Qualifier == "field.Note" && !option.IsAny);
        await Assert.That(IssueQuery.Search.Apply(issues, [], note.Term, null).Single().Issue.Id).IsEqualTo(91);
        await Assert.That(IssueQuery.Engine.Chips(note.Term, options).Single().Value).IsEqualTo(note.Value);
        await Assert.That(options.Any(option => option.Qualifier == "created" && option.Value == "2026-01-10")).IsTrue();
        await Assert.That(options.Any(option => option.Qualifier == "updated" && option.Value == "2026-01-14")).IsTrue();
    }

    [Test]
    public async Task QuotedFieldAlternativesAndLiteralWildcardStayDistinctAsync()
    {
        var first = new NativeIssue(91, 1, "First", null, new("https://github.com/owner/repo/issues/1"),
            "open", null, [], [], null, DateTimeOffset.UnixEpoch)
        {
            Fields =
            [
                new(21, "Priority", "single_select", "High", "red"),
                new(22, "Areas", "multi_select", "UI, design", "blue"),
                new(23, "Pattern", "text", "*"),
            ],
        };
        var second = first with
        {
            Id = 92,
            Number = 2,
            Fields =
            [
                new(21, "Priority", "single_select", "Medium", "yellow"),
                new(22, "Areas", "multi_select", "API", "green"),
                new(23, "Pattern", "text", "other"),
            ],
        };
        ObservedIssue[] issues = [new(first, "first", true), new(second, "second", true),];
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.priority:\"High\",\"Medium\"", null).Count).IsEqualTo(2);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.Areas:\"UI, design\",API", null).Count).IsEqualTo(2);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.Areas:\"UI, design\"", null).Single().Issue.Id).IsEqualTo(91);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "field.Pattern:*", null).Count).IsEqualTo(2);
        var option = new QueryOption("field.Pattern", "*");
        await Assert.That(option.Term).IsEqualTo("field.Pattern:\"*\"");
        await Assert.That(IssueQuery.Search.Apply(issues, [], option.Term, null).Single().Issue.Id).IsEqualTo(91);
        await Assert.That(IssueQuery.Engine.Toggle("field.Pattern:*", option)).IsEqualTo("field.Pattern:\"*\" ");
        await Assert.That(IssueQuery.Engine.RemoveDuplicateFilters("priority:Medium field.Priority:Medium", true))
            .IsEqualTo("priority:Medium ");
        await Assert.That(IssueQuery.Engine.RemoveDuplicateFilters("label:bug label:bug", false))
            .IsEqualTo("label:bug label:bug");
        await Assert.That(IssueQuery.Engine.RemoveDuplicateFilters("label:bug label:bug ", false)).IsEqualTo("label:bug ");
        await Assert.That(IssueQuery.Engine.RemoveDuplicateFilters("field.Pattern:* field.Pattern:\"*\"", true))
            .IsEqualTo("field.Pattern:* field.Pattern:\"*\"");
    }

    [Test]
    public async Task DateInputAcceptsSpacesAndCommitsOnlyCompleteCalendarFiltersAsync()
    {
        var created = new DateTimeOffset(new DateTime(2026, 1, 10, 12, 0, 0, DateTimeKind.Local));
        var issue = new NativeIssue(91, 1, "Work", null, new("https://github.com/owner/repo/issues/1"),
            "open", null, [], [], null, created)
        { CreatedAt = created, };
        ObservedIssue[] issues = [new(issue, "first", true),];
        var options = IssueQuery.Options(null);
        await Assert.That(IssueQuery.Engine.Chips("created: >= ", options)).IsEmpty();
        await Assert.That(IssueQuery.Search.Apply(issues, [], "created: >= ", null).Count).IsEqualTo(1);
        const string query = "created: >= 2026-01-10 ";
        var chip = IssueQuery.Engine.Chips(query, options, false).Single();
        await Assert.That(chip.Value).IsEqualTo(">=2026-01-10");
        await Assert.That(StructuredQueryEngine.Draft(query, [chip,])).IsEqualTo("");
        await Assert.That(IssueQuery.Search.Apply(issues, [], query, null).Count).IsEqualTo(1);
        await Assert.That(IssueQuery.Search.Apply(issues, [], "created: > 2026-01-10", null)).IsEmpty();
        await Assert.That(IssueQuery.Engine.RemoveDuplicateFilters("created: >= 2026-01-10 created:>=2026-01-10", true))
            .IsEqualTo("created: >= 2026-01-10 ");
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new("th-TH");
            await Assert.That(issue.UpdatedLocalDateQuery).IsEqualTo("2026-01-10");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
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