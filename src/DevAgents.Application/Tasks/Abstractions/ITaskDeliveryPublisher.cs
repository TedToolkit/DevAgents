// -----------------------------------------------------------------------
// <copyright file="ITaskDeliveryPublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskDeliveryPublisher
{
    Task VerifyBranchAccessAsync(
        TaskPullRequestIdentity identity, int? number, string token, CancellationToken cancellationToken);

    Task<TaskDraftPullRequestResult> EnsureDraftPullRequestAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken);

    Task<TaskDraftPullRequestResult> MarkPullRequestReadyAsync(
        TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken);

    Task<TaskPullRequestStatusResult> GetPullRequestStatusAsync(
        RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken);

    Task<TaskPullRequestMergeResult> MergePullRequestAsync(
        TaskPullRequestMergeRequest request, string token, CancellationToken cancellationToken);

    Task<bool> CloseUnmergedPullRequestAsync(
        TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token,
        CancellationToken cancellationToken);

    Task DeleteRemoteBranchAsync(
        RepositoryIdentity project, string branchName, string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<long>> AssignSourceIssuesToSelfAsync(
        RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken);

    Task UnassignSourceIssuesFromSelfAsync(
        RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken);
}