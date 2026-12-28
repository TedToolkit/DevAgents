// -----------------------------------------------------------------------
// <copyright file="IReviewWorkflowService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IReviewWorkflowService
{
    event EventHandler<ReviewWorkflowChangedEventArgs>? WorkflowChanged;

    Task<ReviewWorkspaceState> ReadStateAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<ReviewSnapshot> LoadDiffSnapshotAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<(ReviewWorkspaceState State, ReviewSnapshot Snapshot, ReviewRound Round)> SyncSnapshotRoundAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<ReviewWorkspaceState> StartReviewAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<ReviewWorkspaceState> PauseReviewAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<ReviewWorkspaceState> CancelReviewAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, CancellationToken cancellationToken);

    Task<ReviewWorkspaceState> RunAiReviewAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, int roundNumber, CancellationToken cancellationToken);

    Task<ReviewWorkspaceState> SaveTriageAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, ReviewTriageUpdate update, CancellationToken cancellationToken);

    Task<ReviewPublishResult> PublishAndResolveAsync(
        RepositoryIdentity project, NativePullRequest pullRequest, ReviewPublishRequest request, CancellationToken cancellationToken);

    IReadOnlyList<ReviewExecutionSummary> GetExecutionSummaries(Guid? projectStateId = null);

    Task<IReadOnlyList<ReviewExecutionSummary>> LoadProjectSummariesAsync(
        RepositoryIdentity project, CancellationToken cancellationToken);
}