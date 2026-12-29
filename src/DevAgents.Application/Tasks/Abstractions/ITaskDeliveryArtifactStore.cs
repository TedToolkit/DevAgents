// -----------------------------------------------------------------------
// <copyright file="ITaskDeliveryArtifactStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public interface ITaskDeliveryArtifactStore
{
    string PrepareVerificationDirectory(string checkout, int taskId);

    Task<IReadOnlyList<TaskDeliveryPreview>> ReadPreviewsAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, CancellationToken cancellationToken);

    Task RunBuildAsync(
        string checkout, int taskId, TaskDeliveryArtifactSummary summary, string relativePath,
        string focus, Func<Task<bool>>? openFeedback, CancellationToken cancellationToken);

    Task<TaskDeliveryArtifactSummary?> StageAsync(
        string checkout,
        int taskId,
        ProjectDeliveryArtifactOptions? options,
        string worktreePath,
        string? verificationArtifactsDir,
        string? baseCommitSha,
        string? candidateCommitSha,
        int retentionHours,
        CancellationToken cancellationToken);

    Task<TaskDeliveryArtifactSummary> CleanHeavyArtifactsAsync(
        string checkout,
        int taskId,
        TaskDeliveryArtifactSummary current,
        TaskDeliveryArtifactCleanupReason reason,
        CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, TaskDeliveryArtifactSummary>> SweepAsync(
        string checkout,
        IReadOnlyList<PreparedTask> tasks,
        int retentionHours,
        DeliveryReviewCleanupAction reviewAction,
        int quotaMegabytes,
        CancellationToken cancellationToken);
}