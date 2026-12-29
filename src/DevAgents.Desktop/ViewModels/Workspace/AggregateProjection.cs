// -----------------------------------------------------------------------
// <copyright file="AggregateProjection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed record AggregateProjection(ScopeProject[] Projects, Dictionary<(Uri Url, long NativeId), ScopeProject> Owners,
    IReadOnlyList<ManagedIssue> ManagedIssues, IReadOnlyList<QueryOption> Options,
    Dictionary<(Uri Url, long NativeId), ScopeProject> ReviewOwners, IReadOnlyList<ManagedReview> ManagedReviews,
    IReadOnlyList<QueryOption> ReviewOptions, IReadOnlyList<AggregateTaskItem> Tasks,
    IReadOnlyList<AggregateReviewItem> Reviews)
{
    internal static AggregateProjection Build(ScopeProject[] inputs, StringComparer pathComparer, ITaskService? tasksService,
        Func<ScopeProject, PreparedTask, Task> openTask, Func<ScopeProject, int, Task> openReview)
    {
        var projects = inputs.OrderByDescending(item => item.Observation is
        { IsStartupPreview: false, Issues.State: IssueSyncState.Fresh, })
            .ThenBy(item => item.Root.Path, pathComparer).ThenBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(item => (item.Registration.Identity, item.Registration.ProjectStateId))
            .ToArray();
        var owners = IndexOwners(projects, project => project.Observation.Issues.Issues, ProjectRows.IssueIdentity);
        var managed = projects.SelectMany(project => (project.Preview?.ManagedIssues ?? []).Where(issue =>
            owners.GetValueOrDefault(ProjectRows.IssueIdentity(issue.Source)) == project)).ToArray();

        QueryOption[] AggregateOptions(Func<ScopeProject, IReadOnlyList<QueryOption>> select, IReadOnlyList<QueryOption> defaults)
        {
            return projects.SelectMany(select).Concat(defaults)
                .Concat(projects.Select(project => new QueryOption("project", project.Path,
                    DisplayOverride: project.Entry.DisplayName, FullName: project.Registration.LastKnownFullName)))
                .DistinctBy(option => (option.Qualifier, option.Value)).ToArray();
        }

        var options = AggregateOptions(project => IssueQuery.Options(project.Observation.Issues), IssueQuery.Options(null));
        var reviewOwners = IndexOwners(projects, project => project.Observation.Reviews?.Reviews ?? [], ProjectRows.ReviewIdentity);
        var managedReviews = projects.SelectMany(project => (project.Preview?.Reviews ?? []).Where(review =>
            reviewOwners.GetValueOrDefault((review.NativeUrl, review.NativeId)) == project)).ToArray();
        var reviewOptions = AggregateOptions(project => ReviewQuery.Options(project.Observation.Reviews), ReviewQuery.Options(null));

        // Keep task ordering stable as projects alternate between fresh and stale.
        var tasks = projects.OrderBy(project => project.Root.Path, pathComparer)
            .ThenBy(project => project.Path, StringComparer.OrdinalIgnoreCase)
            .SelectMany(project => (project.Preview?.Tasks ?? []).Select(task =>
                new AggregateTaskItem(project.Path, project.Entry.DisplayName, project.Registration.LastKnownFullName ?? project.Path,
                    task, new(project.Root.Path, project.Registration.ProjectStateId, project.Registration.Identity, task.Id),
                    new AsyncRelayCommand(() => openTask(project, task)),
                    IsRunning: tasksService?.IsTaskRunning(project.Registration.ProjectStateId, task.Id) == true))).ToArray();
        var reviews = projects.SelectMany(project => (project.Preview?.Reviews ?? []).Select(review =>
            new AggregateReviewItem(project.Path, review, new AsyncRelayCommand(() => openReview(project, review.Id)))))
            .ToArray();
        return new(projects, owners, managed, options, reviewOwners, managedReviews, reviewOptions, tasks, reviews);
    }

    private static Dictionary<(Uri Url, long NativeId), ScopeProject> IndexOwners<T>(IEnumerable<ScopeProject> projects,
        Func<ScopeProject, IReadOnlyList<T>> items, Func<T, (Uri Url, long NativeId)> identity)
    {
        var owners = new Dictionary<(Uri Url, long NativeId), ScopeProject>();
        foreach (var project in projects)
        {
            foreach (var item in items(project))
            {
                owners.TryAdd(identity(item), project);
            }
        }

        return owners;
    }
}