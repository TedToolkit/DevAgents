// -----------------------------------------------------------------------
// <copyright file="ITaskService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface ITaskService
{
    public event EventHandler<PreparationQueueChangedEventArgs>? PreparationQueueChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    public event EventHandler<TaskWorkflowChangedEventArgs>? WorkflowChanged
    {
        add
        {
        }

        remove
        {
        }
    }

    bool IsPreview
    {
        get
        {
            return false;
        }
    }

    PreparationQueueSnapshot PreparationQueue
    {
        get
        {
            return PreparationQueueSnapshot.Empty;
        }
    }

    bool IsTaskRunning(in Guid projectStateId, int taskId)
    {
        return false;
    }

    Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken);

#pragma warning disable RCS1231 // The asynchronous implementations require by-value parameters.
    Task<TaskProjectView> ReadLocalAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return ReadAsync(project, cancellationToken);
    }

    Task<TaskProjectView> ReadLocalInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        return ReadLocalAsync(project, cancellationToken);
    }
#pragma warning restore RCS1231

    Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken);

    Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken);

    async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken)
    {
        return [await PrepareAsync(project, selection, queue, cancellationToken).ConfigureAwait(false),];
    }

#pragma warning disable RCS1231 // The asynchronous implementations require by-value parameters.
    Task<IReadOnlyList<TaskPreparation>> PrepareGroupedAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, TaskPreparationGranularity granularity, CancellationToken cancellationToken)
    {
        return PrepareGroupedAsync(project, selection, queue, cancellationToken);
    }

    async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedInWorkspaceAsync(string root, Guid projectStateId,
        RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        return [await PrepareInWorkspaceAsync(root, projectStateId, project, selection, queue, cancellationToken).ConfigureAwait(false),];
    }

    Task<IReadOnlyList<TaskPreparation>> PrepareGroupedInWorkspaceAsync(string root, Guid projectStateId,
        RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue,
        TaskPreparationGranularity granularity, CancellationToken cancellationToken)
    {
        return PrepareGroupedInWorkspaceAsync(root, projectStateId, project, selection, queue, cancellationToken);
    }

    Guid EnqueuePreparation(string? root, Guid? projectStateId, RepositoryIdentity project, string projectName,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, TaskPreparationGranularity granularity)
    {
        return Guid.Empty;
    }

    bool CancelQueuedPreparation(Guid requestId)
    {
        return false;
    }

    void ClearRecentPreparationOutcomes()
    {
    }

    Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
        TaskDefinitionEdit edit,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken)
            : Task.FromException(new NotSupportedException("Editing Task definitions is unavailable."));
    }

    Task<TaskValidationResult> ValidateTaskAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled<TaskValidationResult>(cancellationToken)
            : Task.FromException<TaskValidationResult>(new NotSupportedException("Validating Tasks is unavailable."));
    }

    Task<PreparedTask> CreateManualTaskAsync(string root, Guid projectStateId, RepositoryIdentity project, TaskCreateRequest request,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled<PreparedTask>(cancellationToken)
            : Task.FromException<PreparedTask>(new NotSupportedException("Creating manual Tasks is unavailable."));
    }

    Task<TaskFieldSuggestion> SuggestTaskFieldFixAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        string affectedArea, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled<TaskFieldSuggestion>(cancellationToken)
            : Task.FromException<TaskFieldSuggestion>(new NotSupportedException("AI field suggestions are unavailable."));
    }

#pragma warning restore RCS1231

    Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken);

    Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken);

    Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken);

#pragma warning disable RCS1231 // The asynchronous implementations require a by-value cancellation token.
    Task ReconcileAfterRestartAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
    }

    Task RefreshOpenDeliveriesAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
    }

    Task<IReadOnlyList<TaskDeliveryPreview>> ReadDeliveryPreviewsAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, Guid bundleId, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<TaskDeliveryPreview>>([]);
    }

    Task RunDeliveryBuildAsync(
        string root, Guid projectStateId, RepositoryIdentity project, int taskId, Guid bundleId,
        string relativePath, Func<Task<bool>>? openFeedback, CancellationToken cancellationToken)
    {
        return Task.FromException(new NotSupportedException("Running builds is unavailable."));
    }

    Task EditDeliveryFeedbackAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        Guid requestId, DeliveryFeedbackNote original, string? replacement, CancellationToken cancellationToken)
    {
        return Task.FromException(new NotSupportedException("Editing feedback is unavailable."));
    }

    Task DecideDeliveryAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        Guid requestId, string? requestedChanges, CancellationToken cancellationToken)
    {
        return Task.FromException(new NotSupportedException("Delivery approval is unavailable."));
    }

    Task RespondToNeedsInputAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int id,
        string guidance,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken)
            : Task.FromException(new NotSupportedException("Responding to workflow input requests is unavailable."));
    }

    Task<TaskDeliveryDiffSummary> ReadDeliveryDiffSummaryAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<TaskDeliveryDiffSummary>(cancellationToken)
            : Task.FromResult(new TaskDeliveryDiffSummary(false, [], 0, 0, "Unavailable",
                "Code diff inspection is unavailable."));
    }

    Task<TaskDeliveryFileDiff> ReadDeliveryFileDiffAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        string filePath,
        bool loadFull,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<TaskDeliveryFileDiff>(cancellationToken)
            : Task.FromResult(new TaskDeliveryFileDiff(filePath, false, false, 0, "",
                "Code diff inspection is unavailable."));
    }

    Task<PreparedTask?> MarkDeliveryReviewedAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<PreparedTask?>(cancellationToken)
            : Task.FromResult<PreparedTask?>(null);
    }

    Task<PreparedTask?> SetDeliveryPinnedAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        bool pinned,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<PreparedTask?>(cancellationToken)
            : Task.FromResult<PreparedTask?>(null);
    }

    Task<PreparedTask?> CleanDeliveryArtifactsAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int taskId,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<PreparedTask?>(cancellationToken)
            : Task.FromResult<PreparedTask?>(null);
    }

    Task<int> SweepExpiredDeliveryArtifactsAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<int>(cancellationToken)
            : Task.FromResult(0);
    }
#pragma warning restore RCS1231
}