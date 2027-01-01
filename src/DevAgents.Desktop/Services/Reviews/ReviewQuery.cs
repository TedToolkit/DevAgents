// -----------------------------------------------------------------------
// <copyright file="ReviewQuery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class ReviewQuery
{
    public const string DEFAULT_QUERY = WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY;

    internal static StructuredQueryEngine Engine { get; } = new(
        [
            "reviewer", "author", "assignee", "label", "milestone", "base", "head",
            "is", "draft", "no", "sort", "created", "updated", "project",
        ],
        ["reviewer", "author", "assignee", "label", "milestone",],
        ["author", "milestone", "base", "head", "is", "draft", "project",],
        ["state",],
        supportsFieldQualifiers: false);

    public static StructuredSearch<ObservedReview, ManagedReview> Search { get; } = new(
        Engine, token => new ReviewSearchTerm(token), row => new(row.PullRequest),
        item => (item.NativeUrl, item.NativeId, item.Reference));

    public static IReadOnlyList<QueryOption> Options(ReviewObservation? observation)
    {
        var options = new List<QueryOption>()
        {
            new("reviewer", "@me"), new("author", "@me"), new("assignee", "@me"), new("is", "draft"), new("is", "ready"),
        };
        Engine.AddStandardOptions(options);
        if (observation is { Reviews.Count: > 0, })
        {
            var createdDates = new List<DateTimeOffset>();
            var updatedDates = new List<DateTimeOffset>();
            foreach (var observed in observation.Reviews)
            {
                var pr = observed.PullRequest;
                if (!pr.IsOpen)
                {
                    continue;
                }

                foreach (var reviewer in pr.Reviewers)
                {
                    options.Add(new("reviewer", reviewer.Login));
                }

                if (pr.Author?.Login is { } authorLogin)
                {
                    options.Add(new("author", authorLogin));
                }

                foreach (var assignee in pr.Assignees)
                {
                    options.Add(new("assignee", assignee.Login));
                }

                foreach (var label in pr.Labels)
                {
                    options.Add(new("label", label.Name, label.Color));
                }

                if (pr.Milestone is { } milestone)
                {
                    options.Add(new("milestone", milestone.Title));
                }

                if (!string.IsNullOrWhiteSpace(pr.TargetBranch))
                {
                    options.Add(new("base", pr.TargetBranch));
                }

                if (!string.IsNullOrWhiteSpace(pr.SourceBranch))
                {
                    options.Add(new("head", pr.SourceBranch));
                }

                if (pr.CreatedAt is { } createdAt)
                {
                    createdDates.Add(createdAt);
                }

                updatedDates.Add(pr.UpdatedAt);
            }

            StructuredQueryEngine.AddDateOptions(options, "created", createdDates);
            StructuredQueryEngine.AddDateOptions(options, "updated", updatedDates);
        }

        return StructuredQueryEngine.OrderOptions(options);
    }
}