// -----------------------------------------------------------------------
// <copyright file="SearchFields.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal readonly record struct SearchFields(
    Uri Url, long Id, int Number, DateTimeOffset? Created, DateTimeOffset Updated,
    NativeAccount? Author, IReadOnlyList<NativeAccount> Assignees, IReadOnlyList<NativeLabel> Labels, NativeMilestone? Milestone)
{
    public SearchFields(NativeIssue issue)
        : this(issue.Url, issue.Id, issue.Number, issue.CreatedAt, issue.UpdatedAt,
            issue.Author, issue.Assignees, issue.Labels, issue.Milestone)
    {
    }

    public SearchFields(NativePullRequest review)
        : this(review.Url, review.Id, review.Number, review.CreatedAt, review.UpdatedAt,
            review.Author, review.Assignees, review.Labels, review.Milestone)
    {
    }
}