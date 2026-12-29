// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.Delivery.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    public async Task<IReadOnlyList<TaskDeliveryPreview>> ReadDeliveryPreviewsAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, Guid bundleId, CancellationToken cancellationToken)
    {
        var (checkout, summary, _) = await ResolvePreviewAsync(root, projectStateId, project, taskId, bundleId, cancellationToken)
            .ConfigureAwait(false);
        return await deliveryArtifacts!.ReadPreviewsAsync(checkout, taskId, summary, cancellationToken).ConfigureAwait(false);
    }

    public async Task RunDeliveryBuildAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, Guid bundleId,
        string relativePath, Func<Task<bool>>? openFeedback, CancellationToken cancellationToken)
    {
        var (checkout, summary, task) = await ResolvePreviewAsync(root, projectStateId, project, taskId, bundleId, cancellationToken)
            .ConfigureAwait(false);
        var approval = task.Delivery!.ApprovalRequestId;
        async Task<bool> ReturnAsync()
        {
            var (_, current, origin) = await ResolvePreviewAsync(root, projectStateId, project, taskId, bundleId,
                CancellationToken.None).ConfigureAwait(false);
            return current.CandidateSha == summary.CandidateSha
                && origin.Delivery?.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
                && origin.Delivery.ApprovalRequestId == approval
                && await openFeedback!().ConfigureAwait(false);
        }

        await deliveryArtifacts!.RunBuildAsync(checkout, taskId, summary, relativePath, task.Current.Title,
            openFeedback is not null && approval.HasValue && task.Delivery.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL
                ? ReturnAsync : null, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(string Checkout, TaskDeliveryArtifactSummary Summary, PreparedTask Task)> ResolvePreviewAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, Guid bundleId, CancellationToken cancellationToken)
    {
        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var data = await store.ReadAsync(projectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.SingleOrDefault(item => item.Id == taskId);
        if (deliveryArtifacts is null || task?.LastControlAction == TaskControlAction.Cancel
            || task?.Delivery is not { Artifacts: { IsCleaned: false, } summary, } delivery
            || summary.BundleId != bundleId || string.IsNullOrWhiteSpace(summary.CandidateSha)
            || summary.CandidateSha != delivery.LastCommitSha
            || (delivery.ApprovalDefinitionRevision is { } revision && revision != task.Current.Revision))
        {
            throw new InvalidOperationException("This build is no longer available. Refresh Delivery.");
        }

        return (location.Checkout, summary, task);
    }

    public async Task<TaskDeliveryDiffSummary> ReadDeliveryDiffSummaryAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);

        if (deliveryDiffs is null)
        {
            return new(false, [], 0, 0, "Unavailable", "Code diff inspection is unavailable.");
        }

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.FirstOrDefault(item => item.Id == taskId);
        if (task?.Delivery is not { } delivery)
        {
            return new(false, [], 0, 0, "Unavailable", "No delivery record found for this task.");
        }

        return await deliveryDiffs.ReadSummaryAsync(checkout, delivery, taskId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskDeliveryFileDiff> ReadDeliveryFileDiffAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        string filePath,
        bool loadFull,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (deliveryDiffs is null)
        {
            return new(filePath, false, false, 0, "", "Code diff inspection is unavailable.");
        }

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.FirstOrDefault(item => item.Id == taskId);
        if (task?.Delivery is not { } delivery)
        {
            return new(filePath, false, false, 0, "", "No delivery record found for this task.");
        }

        return await deliveryDiffs.ReadFileDiffAsync(checkout, delivery, taskId, filePath, loadFull, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<PreparedTask?> MarkDeliveryReviewedAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.FirstOrDefault(item => item.Id == taskId);
        if (task?.Delivery is not { } delivery)
        {
            return null;
        }

        var now = time.GetUtcNow();
        var reviewAction = workspace.ResolveEffectiveDeliveryReviewCleanupAction(project);
        var updatedArtifacts = delivery.Artifacts;
        if (updatedArtifacts is not null)
        {
            updatedArtifacts = updatedArtifacts with { ReviewedAt = now, };
            if (delivery.DeliveryPhase != TaskDeliveryPhases.AWAITING_APPROVAL
                && !updatedArtifacts.IsCleaned
                && !updatedArtifacts.IsPinned
                && reviewAction == DeliveryReviewCleanupAction.CleanImmediately
                && deliveryArtifacts is not null)
            {
                updatedArtifacts = await deliveryArtifacts.CleanHeavyArtifactsAsync(
                    checkout, taskId, updatedArtifacts, TaskDeliveryArtifactCleanupReason.Reviewed, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var updatedDelivery = delivery with { Artifacts = updatedArtifacts, UpdatedAt = now, };
        await SaveDeliveryUpdateAsync(projectStateId, project, checkout, taskId, updatedDelivery, cancellationToken)
            .ConfigureAwait(false);
        workflowCoordinator?.NotifyWorkflowChanged(projectStateId, project, taskId, "Delivery", "Marked delivery as reviewed.");
        return task with { Delivery = updatedDelivery, };
    }

    public async Task<PreparedTask?> SetDeliveryPinnedAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        bool pinned,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.FirstOrDefault(item => item.Id == taskId);
        if (task?.Delivery?.Artifacts is not { } artifacts)
        {
            return null;
        }

        var updatedArtifacts = artifacts with { IsPinned = pinned, };
        var updatedDelivery = task.Delivery with { Artifacts = updatedArtifacts, UpdatedAt = time.GetUtcNow(), };
        await SaveDeliveryUpdateAsync(projectStateId, project, checkout, taskId, updatedDelivery, cancellationToken)
            .ConfigureAwait(false);
        workflowCoordinator?.NotifyWorkflowChanged(projectStateId, project, taskId, "Delivery",
            pinned ? "Pinned delivery artifacts." : "Unpinned delivery artifacts.");
        return task with { Delivery = updatedDelivery, };
    }

    public async Task<PreparedTask?> CleanDeliveryArtifactsAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var task = data.Tasks.FirstOrDefault(item => item.Id == taskId);
        if (task?.Delivery?.Artifacts is not { } artifacts || deliveryArtifacts is null)
        {
            return null;
        }

        var cleaned = await deliveryArtifacts.CleanHeavyArtifactsAsync(
            checkout, taskId, artifacts, TaskDeliveryArtifactCleanupReason.Manual, cancellationToken)
            .ConfigureAwait(false);
        var updatedDelivery = task.Delivery with { Artifacts = cleaned, UpdatedAt = time.GetUtcNow(), };
        await SaveDeliveryUpdateAsync(projectStateId, project, checkout, taskId, updatedDelivery, cancellationToken)
            .ConfigureAwait(false);
        workflowCoordinator?.NotifyWorkflowChanged(projectStateId, project, taskId, "Delivery", "Cleaned delivery artifacts.");
        return task with { Delivery = updatedDelivery, };
    }

    public async Task<int> SweepExpiredDeliveryArtifactsAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);

        if (deliveryArtifacts is null)
        {
            return 0;
        }

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var checkout = location.Checkout;
        var data = await store.ReadAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var retentionHours = workspace.ResolveEffectiveDeliveryArtifactRetentionHours(project);
        var reviewAction = workspace.ResolveEffectiveDeliveryReviewCleanupAction(project);
        var quotaMegabytes = workspace.ResolveEffectiveDeliveryArtifactQuotaMegabytes(project);
        var updated = await deliveryArtifacts.SweepAsync(
            checkout, data.Tasks, retentionHours, reviewAction, quotaMegabytes, cancellationToken)
            .ConfigureAwait(false);
        if (updated.Count == 0)
        {
            return 0;
        }

        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var nextTasks = claim.Data.Tasks.Select(t =>
            updated.TryGetValue(t.Id, out var summary) && t.Delivery is not null
                ? t with { Delivery = t.Delivery with { Artifacts = summary, }, }
                : t).ToArray();
        await claim.CommitAsync(claim.Data with { Tasks = nextTasks, }, cancellationToken).ConfigureAwait(false);
        return updated.Count;
    }

    private async Task SaveDeliveryUpdateAsync(
        Guid projectStateId,
        RepositoryIdentity project,
        string checkout,
        int taskId,
        TaskDeliveryRecord updatedDelivery,
        CancellationToken cancellationToken)
    {
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var nextTasks = claim.Data.Tasks.Select(t =>
            t.Id == taskId && t.Delivery is { } current && current.ApprovalRequestId == updatedDelivery.ApprovalRequestId
                && current.LastCommitSha == updatedDelivery.LastCommitSha
                && current.Artifacts?.StagedAt == updatedDelivery.Artifacts?.StagedAt
                ? t with { Delivery = current with { Artifacts = updatedDelivery.Artifacts, UpdatedAt = updatedDelivery.UpdatedAt, }, }
                : t).ToArray();
        await claim.CommitAsync(claim.Data with { Tasks = nextTasks, }, cancellationToken).ConfigureAwait(false);
    }
}