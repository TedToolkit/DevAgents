// -----------------------------------------------------------------------
// <copyright file="ReviewIntake.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Issues;

public static class ReviewIntake
{
    public static string Revision(NativePullRequest pullRequest, long repositoryId = 0)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        var canonical = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1,
            repositoryId = Id(repositoryId),
            pullRequestId = Id(pullRequest.Id),
            number = pullRequest.Number,
            title = pullRequest.Title,
            body = pullRequest.Body,
            state = pullRequest.State,
            sourceBranch = pullRequest.SourceBranch,
            targetBranch = pullRequest.TargetBranch,
            sourceRepositoryUrl = pullRequest.SourceRepositoryUrl?.AbsoluteUri,
            headSha = pullRequest.HeadSha,
            isDraft = pullRequest.IsDraft,
            reviewers = pullRequest.Reviewers.OrderBy(item => item.Id).Select(item => new { id = Id(item.Id), login = item.Login, }),
            assignees = pullRequest.Assignees.OrderBy(item => item.Id).Select(item => new { id = Id(item.Id), login = item.Login, }),
            labels = pullRequest.Labels.OrderBy(item => item.Id)
                .Select(item => new { id = Id(item.Id), name = item.Name, color = item.Color, }),
            milestone = pullRequest.Milestone is { } milestone
                ? new { id = Id(milestone.Id), number = milestone.Number, title = milestone.Title, state = milestone.State, }
                : null,
        });
        return $"v1:{pullRequest.UpdatedAt.UtcDateTime:O}:{Convert.ToHexStringLower(SHA256.HashData(canonical))}";
    }

    public static ObservedReview Observe(NativePullRequest pullRequest, ProjectRegistration project)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(project);
        return new(pullRequest, Revision(pullRequest, project.Identity.RepositoryId));
    }

    public static IReadOnlyList<ObservedReview> Observe(IEnumerable<NativePullRequest> pullRequests, ProjectRegistration project)
    {
        ArgumentNullException.ThrowIfNull(pullRequests);
        ArgumentNullException.ThrowIfNull(project);
        var result = new Dictionary<long, ObservedReview>();
        foreach (var pullRequest in pullRequests)
        {
            result[pullRequest.Id] = Observe(pullRequest, project);
        }

        return result.Values.OrderByDescending(item => item.PullRequest.Number).ToArray();
    }

    private static string Id(long id)
    {
        return id.ToString(CultureInfo.InvariantCulture);
    }
}