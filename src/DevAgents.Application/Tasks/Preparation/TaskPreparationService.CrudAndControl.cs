// -----------------------------------------------------------------------
// <copyright file="TaskPreparationService.CrudAndControl.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Schema;

using DevAgents.Agents;
using DevAgents.Agents.Evaluators;
using DevAgents.Agents.Validation;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Tasks;

public sealed partial class TaskPreparationService
{
    public async Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var state = workspace.State;
        var location = ProjectLocation(state, project);
        if (workflowCoordinator is not null)
        {
            await workflowCoordinator.ReconcileOrphanedRunsAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
        }

        var data = await store.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        var current = workspace.State;
        if (current.Root != state.Root || ProjectLocation(current, project) != location)
        {
            throw new InvalidOperationException("The selected Workspace changed.");
        }

        var remoteTasks = data.Tasks
            .Where(task => !task.IsArchived && (!task.Current.IsManual || task.Current.Sources.Count > 0))
            .ToArray();
        TaskProjectReadSnapshot? snapshot = null;
        string? snapshotError = null;
        IReadOnlyList<ManagedIssue>? cachedIssues = null;
        if (remoteTasks.Length > 0)
        {
            try
            {
                var branches = remoteTasks.Select(task => task.Current.TargetBranch).Distinct(StringComparer.Ordinal).ToArray();
                var sources = remoteTasks.SelectMany(task => task.Current.Sources.Select(item => item.Source)).Distinct().ToArray();
                snapshot = await workspace.CaptureTaskReadSnapshotAsync(project, branches, sources, cancellationToken)
                    .ConfigureAwait(false);
                if (managedIssues is not null)
                {
                    cachedIssues = await managedIssues.ReadAsync(project, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException
                or UnauthorizedAccessException or ArgumentException)
            {
                snapshotError = exception.Message;
            }
        }

        var views = new List<TaskOverview>(data.Tasks.Count);
        foreach (var task in data.Tasks)
        {
            views.Add(await OverviewAsync(location, project, task, data, snapshot, snapshotError, cachedIssues, cancellationToken)
                .ConfigureAwait(false));
        }

        if (workspace.State.Root != state.Root || ProjectLocation(workspace.State, project) != location)
        {
            throw new InvalidOperationException("The selected Workspace changed.");
        }

        return new(views.ToArray(), data.Preparations, data.IssueSnapshots, data.Inventories);
    }

    public Task<TaskProjectView> ReadLocalAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var location = ProjectLocation(workspace.State, project);
        return ReadLocalAtLocationAsync(location, project, cancellationToken);
    }

    public async Task<TaskProjectView> ReadLocalInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);
        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        return await ReadLocalAtLocationAsync(location, project, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TaskProjectView> ReadLocalAtLocationAsync((Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project, CancellationToken cancellationToken)
    {
        if (workflowCoordinator is not null)
        {
            await workflowCoordinator.ReconcileOrphanedRunsAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
        }

        var data = await store.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        var views = new TaskOverview[data.Tasks.Count];
        for (var i = 0; i < data.Tasks.Count; i++)
        {
            views[i] = LocalOverview(location, data.Tasks[i], data);
        }

        return new(views, data.Preparations, data.IssueSnapshots, data.Inventories);
    }

    private TaskOverview LocalOverview((Guid WorkspaceId, Guid ProjectStateId, string Checkout) location, PreparedTask task,
        TaskProjectData data)
    {
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return new(task, PreparedTaskStatus.Cancelled, null);
        }

        if (task.IsDone)
        {
            return new(task, PreparedTaskStatus.Done, null);
        }

        var prereqState = TaskPrerequisiteState.Evaluate(task, data.Tasks);
        if (prereqState.HasCancelledPrerequisites)
        {
            return new(task, PreparedTaskStatus.Blocked, prereqState.FormatCancelledBlocker(),
                CanQueue: false, CanPause: false, CanCancel: true);
        }

        if (task.Current.ConfirmationItems is { Count: > 0, } confirmationItems)
        {
            var confirmationSummary = confirmationItems.Count == 1
                ? confirmationItems[0].Question
                : $"{confirmationItems[0].Question} (+{confirmationItems.Count - 1})";
            return new(task, PreparedTaskStatus.NeedsConfirmation, confirmationSummary, CanQueue: false, CanPause: false, CanCancel: true);
        }

        var isRunning = workflowCoordinator?.IsExecuting(location.ProjectStateId, task.Id) == true;
        if (task.QueueOrder is null || task.HasUnstartedQueueEntry)
        {
            return new(task, PreparedTaskStatus.Backlog, null, CanQueue: true, CanCancel: true, IsRunning: isRunning);
        }

        if (task.LastControlAction == TaskControlAction.Pause)
        {
            return new(task, PreparedTaskStatus.Paused, null, CanQueue: true, CanCancel: true, IsRunning: isRunning);
        }

        if (prereqState.HasPendingPrerequisites)
        {
            return new(task, PreparedTaskStatus.Blocked, "Prerequisite outcomes are outstanding.",
                CanQueue: false, CanPause: false, CanCancel: true, IsRunning: isRunning);
        }

        if (task.IsDelivering)
        {
            return new(task, PreparedTaskStatus.Delivering, task.Delivery?.StatusMessage,
                CanQueue: false, CanPause: isRunning, CanCancel: true, IsRunning: isRunning);
        }

        return new(task, PreparedTaskStatus.Ready, null,
            CanQueue: TaskWorkflowValidation.HasFailedAttempt(task), CanPause: true, CanCancel: true, IsRunning: isRunning);
    }

    public async Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var location = ProjectLocation(workspace.State, project);
        PreparedTask started;
        IReadOnlyList<PreparedTask> updatedTasks;
        var alreadyQueued = false;
        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var data = claim.Data;
            var task = data.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The Task is no longer available.");
            if (task.LastControlAction == TaskControlAction.Cancel)
            {
                throw new InvalidOperationException("A cancelled Task cannot be restarted.");
            }

            if (task.IsDone)
            {
                throw new InvalidOperationException("A completed Task cannot be restarted.");
            }

            if (task.Current.ConfirmationItems is { Count: > 0, })
            {
                throw new InvalidOperationException("Confirm or edit the Task definition before queuing.");
            }

            var prereqState = TaskPrerequisiteState.Evaluate(task, data.Tasks);
            if (prereqState.HasCancelledPrerequisites)
            {
                throw new InvalidOperationException(prereqState.FormatCancelledBlocker());
            }

            var completeness = TaskCompletenessEvaluator.EvaluateDeterministic(task.Current);
            if (!completeness.IsComplete)
            {
                await RecordValidationAttemptAsync(claim, task, completeness, time.GetUtcNow(), null, cancellationToken)
                    .ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"Task {task.Reference} is incomplete and cannot enter the workflow: {completeness.Summary}");
            }

            if (task.QueueOrder is not null && !task.HasUnstartedQueueEntry && task.LastControlAction != TaskControlAction.Pause
                && !TaskWorkflowValidation.HasFailedAttempt(task))
            {
                started = task;
                updatedTasks = data.Tasks;
                alreadyQueued = true;
            }
            else if (task.Current.IsManual && task.Current.Sources.Count == 0)
            {
                var order = task.QueueOrder ?? (data.Tasks.Max(item => item.QueueOrder) ?? 0) + 1;
                started = StartTask(task, project) with { QueueOrder = order, };
                updatedTasks = data.Tasks.Select(item => item.Id == id ? started : item).ToArray();
                await claim.CommitAsync(data with { Tasks = updatedTasks, }, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var (context, branch) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);
                if (!task.Current.IsManual)
                {
                    RequireCurrentTarget(task, branch);
                }

                var definitions = await CurrentTaskDefinitionsAsync(project, task.Current, data, true, cancellationToken)
                    .ConfigureAwait(false);
                var definitionLease = managedIssues is null || definitions is null ? Stream.Null
                    : await managedIssues.ClaimCurrentAsync(context, definitions, cancellationToken).ConfigureAwait(false);
                await using var definitionLifetime = definitionLease.ConfigureAwait(false);

                var order = task.QueueOrder ?? (data.Tasks.Max(item => item.QueueOrder) ?? 0) + 1;
                started = StartTask(task, project) with { QueueOrder = order, };
                updatedTasks = data.Tasks.Select(item => item.Id == id ? started : item).ToArray();
                var updated = data with
                {
                    Tasks = updatedTasks,
                };
                await workspace.CommitTaskContextAsync(
                    context,
                    new Dictionary<string, string>() { [branch.Branch] = branch.Revision, },
                    cancellation => claim.CommitAsync(updated, cancellation),
                    cancellationToken,
                    Discussions(definitions)).ConfigureAwait(false);
            }
        }

        if (!alreadyQueued)
        {
            await PublishTaskControlActivityAsync(location.ProjectStateId, project, started, TaskControlAction.Start,
                cancellationToken).ConfigureAwait(false);
        }

        if (workflowCoordinator is null || workspace.State.Root is not { } root
            || TaskPrerequisiteState.Evaluate(started, updatedTasks).HasBlockingPrerequisites)
        {
            return;
        }

        await workflowCoordinator.StartOrResumeAsync(
            root, location.ProjectStateId, project, id, ValidateTaskAsync, cancellationToken).ConfigureAwait(false);
    }

    public async Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
        TaskDefinitionEdit edit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(edit);
        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);

        if (edit.ConfirmationAnswers is { } answers)
        {
            await workspace.CheckAggregateChatTextAsync(string.Join("\n", answers), cancellationToken).ConfigureAwait(false);
        }

        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("The selected Task no longer exists.");
        if (edit.UpdatePrerequisites)
        {
            var nextPrerequisites = edit.Prerequisites ?? [];
            var resolved = new TaskPrerequisite[nextPrerequisites.Count];
            for (var i = 0; i < nextPrerequisites.Count; i++)
            {
                var prerequisite = nextPrerequisites[i];
                if (prerequisite.TaskId is { } depId)
                {
                    var depTask = claim.Data.Tasks.FirstOrDefault(item => item.Id == depId)
                        ?? throw new InvalidOperationException($"Prerequisite Task &{depId} no longer exists.");
                    resolved[i] = prerequisite with { TargetBranch = depTask.Current.TargetBranch, };
                }
                else
                {
                    resolved[i] = prerequisite;
                }
            }

            var nextIds = resolved.Select(item => item.TaskId).OfType<int>().ToHashSet();
            var removedCancelledIds = task.Current.Prerequisites
                .Select(item => item.TaskId)
                .OfType<int>()
                .Where(depId => !nextIds.Contains(depId))
                .Distinct()
                .Where(depId => claim.Data.Tasks.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel)
                .ToArray();
            var hasRemainingCancelled = nextIds.Any(depId =>
                claim.Data.Tasks.FirstOrDefault(item => item.Id == depId)?.LastControlAction == TaskControlAction.Cancel);
            var confirmationItems = edit.ConfirmationItems;
            var updateConfirmations = edit.UpdateConfirmationItems;
            if (removedCancelledIds.Length > 0 && !hasRemainingCancelled && !edit.ClearConfirmationItems)
            {
                var refs = string.Join(", ", removedCancelledIds.Select(depId => $"&{depId}"));
                var revalidationItem = new TaskConfirmationItem(
                    $"Cancelled prerequisite {refs} was removed. Run Validate before starting.",
                    "Review the Task definition and click Validate to confirm scope and acceptance criteria without the cancelled dependency.",
                    nameof(TaskDefinition.Prerequisites));
                var existingItems = (updateConfirmations ? confirmationItems : task.Current.ConfirmationItems) ?? [];
                var merged = existingItems.Where(item => item is not null).ToList();
                if (!merged.Any(item => string.Equals(item.AffectedArea, revalidationItem.AffectedArea, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(item.Question, revalidationItem.Question, StringComparison.Ordinal)))
                {
                    merged.Add(revalidationItem);
                }

                confirmationItems = merged.ToArray();
                updateConfirmations = true;
            }

            edit = edit with
            {
                Prerequisites = resolved,
                ConfirmationItems = confirmationItems,
                UpdateConfirmationItems = updateConfirmations,
            };
        }

        var coalesce = VerifiedTaskAdmission.CanCoalesceHumanDraft(claim.Data, task);
        var definition = TaskDefinitionEditing.Apply(task, expectedRevision, edit, preserveRevision: coalesce);
        if (!TaskDefinitionEditing.HasChanges(task.Current, definition))
        {
            return;
        }

        var scope = new ChatContext(location.ProjectStateId, project, TaskId: id);
        if (task.Current.IsManual)
        {
            var localDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(
                    $"{project.RepositoryId}|{definition.TargetBranch}|{definition.PlanningRevision}")));
            await claim.AdmitAsync(VerifiedTaskAdmission.CreateHumanRevision(claim.Data, task, definition, scope,
                localDigest, time.GetUtcNow(), inPlaceDraft: coalesce), cancellationToken).ConfigureAwait(false);
            return;
        }

        if (!task.Current.IsManual)
        {
            var activeLocation = ProjectLocation(workspace.State, project);
            if (activeLocation.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
            {
                throw new InvalidOperationException("The selected Project changed. Reopen the Task before editing.");
            }
        }

        var (context, branch) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);
        RequireCurrentTarget(task, branch);

        var definitions = await CurrentTaskDefinitionsAsync(project, task.Current, claim.Data, true, cancellationToken)
            .ConfigureAwait(false);
        var definitionLease = managedIssues is null || definitions is null ? Stream.Null
            : await managedIssues.ClaimCurrentAsync(context, definitions, cancellationToken).ConfigureAwait(false);
        await using var definitionLifetime = definitionLease.ConfigureAwait(false);
        await workspace.CommitTaskContextAsync(context, new Dictionary<string, string>() { [branch.Branch] = branch.Revision, },
            cancellation => claim.AdmitAsync(VerifiedTaskAdmission.CreateHumanRevision(claim.Data, task, definition, scope,
                TaskRevisionProof.ContextDigest(context, task, branch), time.GetUtcNow(), inPlaceDraft: coalesce), cancellation),
            cancellationToken, Discussions(definitions)).ConfigureAwait(false);
    }

    public async Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
    {
        if (action == TaskControlAction.Start)
        {
            await QueueAsync(project, id, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (action is not (TaskControlAction.Pause or TaskControlAction.Cancel))
        {
            throw new ArgumentOutOfRangeException(nameof(action));
        }

        await PauseOrCancelAsync(ProjectLocation(workspace.State, project), project, id, action, requireActiveWorkspace: true,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task PauseOrCancelAsync((Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project, int id, TaskControlAction action, bool requireActiveWorkspace, CancellationToken cancellationToken)
    {
        PreparedTask updated;
        IReadOnlyList<TaskPreparation> preparations;

        // Release the claim before the workflow settles the interruption on the same store.
        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var task = claim.Data.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The Task is no longer available.");
            if (task.LastControlAction == action)
            {
                return;
            }

            if (task.LastControlAction == TaskControlAction.Cancel || task.IsDone
                || (action == TaskControlAction.Pause
                    && (task.QueueOrder is null || TaskPrerequisiteState.Evaluate(task, claim.Data.Tasks).HasBlockingPrerequisites)))
            {
                throw new InvalidOperationException("The selected Task cannot perform this action in its current state.");
            }

            if (requireActiveWorkspace && ProjectLocation(workspace.State, project) != location)
            {
                throw new InvalidOperationException("The selected Workspace changed.");
            }

            var nextData = action == TaskControlAction.Cancel
                ? ApplyCancelWithDownstreamBlocking(claim.Data, id)
                : claim.Data with
                {
                    Tasks = claim.Data.Tasks.Select(item => item.Id == id ? AddControlEvent(task, action) : item).ToArray(),
                };
            await claim.CommitAsync(nextData, cancellationToken).ConfigureAwait(false);
            updated = nextData.Tasks.Single(item => item.Id == id);
            preparations = nextData.Preparations;
        }

        if (action == TaskControlAction.Cancel)
        {
            await ResolveTaskPreparationAttentionAsync(location.ProjectStateId, preparations, id, cancellationToken)
                .ConfigureAwait(false);
        }

        await PublishTaskControlActivityAsync(location.ProjectStateId, project, updated, action, cancellationToken)
            .ConfigureAwait(false);
        if (workflowCoordinator is null)
        {
            return;
        }

        if (action == TaskControlAction.Pause)
        {
            await workflowCoordinator.PauseAsync(location.ProjectStateId, id, cancellationToken).ConfigureAwait(false);
        }
        else if (action == TaskControlAction.Cancel)
        {
            await workflowCoordinator.CancelAsync(
                location.ProjectStateId,
                project,
                location.Checkout,
                id,
                updated.WorktreeBranch ?? updated.Current.WorktreeBranch,
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        if (WorkspacePaths.SamePath(root, workspace.State.Root)
            && workspace.State.Manifest is not null
            && workspace.State.Projects.Any(item =>
                item.Registration.Identity == project && item.Registration.ProjectStateId == projectStateId))
        {
            await ControlAsync(project, id, action, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (action is TaskControlAction.Pause or TaskControlAction.Cancel)
        {
            var (localLocation, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            await PauseOrCancelAsync(localLocation, project, id, action, requireActiveWorkspace: false, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (action == TaskControlAction.Start)
        {
            var (localLocation, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            var localData = await store.ReadAsync(projectStateId, project, localLocation.Checkout, cancellationToken)
                .ConfigureAwait(false);
            var targetTask = localData.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The Task is no longer available.");
            if (targetTask.Current.IsManual && targetTask.Current.Sources.Count == 0)
            {
                await QueueLocalManualInWorkspaceAsync(root, projectStateId, project, localLocation.Checkout, id, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
        }

        string crossCheckout;
        using var catalog = workspace.CreateCatalogWorkspace();
        try
        {
            await catalog.OpenCatalogAsync(root, cancellationToken, honorCachedInterval: true).ConfigureAwait(false);
            var catalogLocation = ProjectLocation(catalog.State, project);
            if (catalogLocation.ProjectStateId != projectStateId)
            {
                throw new InvalidOperationException("The selected Project changed. Refresh before controlling Tasks.");
            }

            crossCheckout = catalogLocation.Checkout;
            var service = new TaskPreparationService(catalog, store, agents, time, managedIssues?.ForWorkspace(catalog), activity);
            await service.ControlAsync(project, id, action, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await catalog.CloseAsync(CancellationToken.None).ConfigureAwait(false);
        }

        if (workflowCoordinator is null || action != TaskControlAction.Start)
        {
            return;
        }

        var reloadedData = await store.ReadAsync(projectStateId, project, crossCheckout, cancellationToken).ConfigureAwait(false);
        var startedTask = reloadedData.Tasks.SingleOrDefault(item => item.Id == id);
        if (startedTask is null || TaskPrerequisiteState.Evaluate(startedTask, reloadedData.Tasks).HasBlockingPrerequisites)
        {
            return;
        }

        await workflowCoordinator.StartOrResumeAsync(
            root, projectStateId, project, id, ValidateTaskAsync, cancellationToken).ConfigureAwait(false);
    }

    private async Task QueueLocalManualInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        string checkout, int id, CancellationToken cancellationToken)
    {
        PreparedTask started;
        IReadOnlyList<PreparedTask> updatedTasks;
        var alreadyQueued = false;
        var claim = await store.BeginUnitOfWorkAsync(projectStateId, project, checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var data = claim.Data;
            var task = data.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The Task is no longer available.");
            if (task.LastControlAction == TaskControlAction.Cancel)
            {
                throw new InvalidOperationException("A cancelled Task cannot be restarted.");
            }

            if (task.IsDone)
            {
                throw new InvalidOperationException("A completed Task cannot be restarted.");
            }

            if (task.Current.ConfirmationItems is { Count: > 0, })
            {
                throw new InvalidOperationException("Confirm or edit the Task definition before queuing.");
            }

            var prereqState = TaskPrerequisiteState.Evaluate(task, data.Tasks);
            if (prereqState.HasCancelledPrerequisites)
            {
                throw new InvalidOperationException(prereqState.FormatCancelledBlocker());
            }

            var completeness = TaskCompletenessEvaluator.EvaluateDeterministic(task.Current);
            if (!completeness.IsComplete)
            {
                await RecordValidationAttemptAsync(claim, task, completeness, time.GetUtcNow(), null, cancellationToken)
                    .ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"Task {task.Reference} is incomplete and cannot enter the workflow: {completeness.Summary}");
            }

            if (task.QueueOrder is not null && !task.HasUnstartedQueueEntry && task.LastControlAction != TaskControlAction.Pause
                && !TaskWorkflowValidation.HasFailedAttempt(task))
            {
                started = task;
                updatedTasks = data.Tasks;
                alreadyQueued = true;
            }
            else
            {
                var order = task.QueueOrder ?? (data.Tasks.Max(item => item.QueueOrder) ?? 0) + 1;
                started = StartTask(task, project) with { QueueOrder = order, };
                updatedTasks = data.Tasks.Select(item => item.Id == id ? started : item).ToArray();
                await claim.CommitAsync(data with { Tasks = updatedTasks, }, cancellationToken).ConfigureAwait(false);
            }
        }

        if (!alreadyQueued)
        {
            await PublishTaskControlActivityAsync(projectStateId, project, started, TaskControlAction.Start,
                cancellationToken).ConfigureAwait(false);
        }

        if (workflowCoordinator is null || TaskPrerequisiteState.Evaluate(started, updatedTasks).HasBlockingPrerequisites)
        {
            return;
        }

        await workflowCoordinator.StartOrResumeAsync(
            root, projectStateId, project, id, ValidateTaskAsync, cancellationToken).ConfigureAwait(false);
    }

    private TaskProjectData ApplyCancelWithDownstreamBlocking(TaskProjectData data, int cancelledId)
    {
        return data with
        {
            Tasks = data.Tasks.Select(item =>
            {
                if (item.Id == cancelledId)
                {
                    return AddControlEvent(item, TaskControlAction.Cancel);
                }

                if (!item.IsArchived && item.QueueOrder is not null && item.LastControlAction != TaskControlAction.Pause
                    && item.Current.Prerequisites.Any(prereq => prereq.TaskId == cancelledId))
                {
                    return AddControlEvent(item, TaskControlAction.Pause);
                }

                return item;
            }).ToArray(),
        };
    }

    private PreparedTask StartTask(PreparedTask task, RepositoryIdentity project)
    {
        var required = task.FrozenDeliveryApproval ?? task.Current.RequireDeliveryApproval ?? workspace.RequiresDeliveryApproval(project);
        return AddControlEvent(task, TaskControlAction.Start) with { DeliveryApprovalRequired = required, };
    }

    private PreparedTask AddControlEvent(PreparedTask task, TaskControlAction action)
    {
        return task with { ControlHistory = [.. task.ControlHistory ?? [], new(action, time.GetUtcNow(), task.Current.Revision),], };
    }

    private async Task<TaskOverview> OverviewAsync((Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project, PreparedTask task, TaskProjectData data, TaskProjectReadSnapshot? snapshot,
        string? snapshotError, IReadOnlyList<ManagedIssue>? cachedIssues, CancellationToken cancellationToken)
    {
        if (task.LastControlAction == TaskControlAction.Cancel)
        {
            return new(task, PreparedTaskStatus.Cancelled, null);
        }

        if (task.IsDone)
        {
            return new(task, PreparedTaskStatus.Done, null);
        }

        var prereqState = TaskPrerequisiteState.Evaluate(task, data.Tasks);
        if (prereqState.HasCancelledPrerequisites)
        {
            return new(task, PreparedTaskStatus.Blocked, prereqState.FormatCancelledBlocker(),
                CanQueue: false, CanPause: false, CanCancel: true);
        }

        if (task.Current.ConfirmationItems is { Count: > 0, } confirmationItems)
        {
            var confirmationSummary = confirmationItems.Count == 1
                ? confirmationItems[0].Question
                : $"{confirmationItems[0].Question} (+{confirmationItems.Count - 1})";
            return new(task, PreparedTaskStatus.NeedsConfirmation, confirmationSummary, CanQueue: false, CanPause: false, CanCancel: true);
        }

        var isRunning = workflowCoordinator?.IsExecuting(location.ProjectStateId, task.Id) == true;
        string? blocker = null;
        try
        {
            if (snapshotError is not null)
            {
                throw new InvalidOperationException(snapshotError);
            }

            if (task.Current.IsManual && task.Current.Sources.Count == 0)
            {
                if (task.QueueOrder is null || task.HasUnstartedQueueEntry)
                {
                    return new(task, PreparedTaskStatus.Backlog, null, true, CanCancel: true, IsRunning: isRunning);
                }

                if (task.LastControlAction == TaskControlAction.Pause)
                {
                    return new(task, PreparedTaskStatus.Paused, null, true, CanCancel: true, IsRunning: isRunning);
                }

                if (task.IsDelivering)
                {
                    return prereqState.HasPendingPrerequisites
                        ? new(task, PreparedTaskStatus.Blocked, "Prerequisite outcomes are outstanding.",
                            CanQueue: false, CanPause: false, CanCancel: true, IsRunning: isRunning)
                        : new(task, PreparedTaskStatus.Delivering, task.Delivery?.StatusMessage,
                            CanQueue: false, CanPause: true, CanCancel: true, IsRunning: isRunning);
                }

                return prereqState.HasPendingPrerequisites
                    ? new(task, PreparedTaskStatus.Blocked, "Prerequisite outcomes are outstanding.",
                        CanQueue: false, CanPause: false, CanCancel: true, IsRunning: isRunning)
                    : new(task, PreparedTaskStatus.Ready, null,
                        CanQueue: TaskWorkflowValidation.HasFailedAttempt(task), CanPause: true, CanCancel: true,
                        IsRunning: isRunning);
            }

            TaskWorkspaceContext context;
            TaskBranchContext target;
            IReadOnlyDictionary<long, NativeIssueDiscussion>? discussions = null;
            if (snapshot is not null && task.Current.Sources.Count > 0)
            {
                (context, target, discussions) = snapshot.ResolveTask(
                    task.Current.Sources.Select(item => item.Source).ToArray(),
                    task.Current.TargetBranch);
            }
            else
            {
                (context, target) = await CaptureTaskTargetAsync(location, project, task, cancellationToken).ConfigureAwait(false);
            }

            if ((context.WorkspaceId, context.Registration.ProjectStateId, context.WorkingDirectory) != location)
            {
                throw new InvalidOperationException("The selected Workspace changed.");
            }

            RequireCurrentTarget(task, target);
            var definitions = await CurrentTaskDefinitionsAsync(project, task.Current, data, true, cancellationToken, cachedIssues)
                .ConfigureAwait(false);
            if (managedIssues is not null && definitions is not null)
            {
                if (cachedIssues is not null && discussions is not null)
                {
                    ManagedIssueService.ValidateCurrent(context, definitions, cachedIssues, discussions);
                }
                else
                {
                    var claim = await managedIssues.ClaimCurrentAsync(context, definitions, cancellationToken).ConfigureAwait(false);
                    await claim.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException or IOException
            or UnauthorizedAccessException or ArgumentException)
        {
            blocker = exception.Message;
        }

        if (task.QueueOrder is null || task.HasUnstartedQueueEntry)
        {
            return new(task, PreparedTaskStatus.Backlog, blocker, blocker is null, CanCancel: true, IsRunning: isRunning);
        }

        if (task.LastControlAction == TaskControlAction.Pause)
        {
            return new(task, PreparedTaskStatus.Paused, blocker, blocker is null, CanCancel: true, IsRunning: isRunning);
        }

        var isPrerequisiteBlocked = prereqState.HasBlockingPrerequisites;
        if (blocker is null && isPrerequisiteBlocked)
        {
            blocker = "Prerequisite outcomes are outstanding.";
        }

        if (blocker is null && task.IsDelivering)
        {
            return new(task, PreparedTaskStatus.Delivering, task.Delivery?.StatusMessage,
                CanQueue: false, CanPause: true, CanCancel: true, IsRunning: isRunning);
        }

        var canRetryFailed = !isPrerequisiteBlocked && TaskWorkflowValidation.HasFailedAttempt(task);
        return blocker is null
            ? new(task, PreparedTaskStatus.Ready, null, CanQueue: canRetryFailed, CanPause: true, CanCancel: true, IsRunning: isRunning)
            : new(task, PreparedTaskStatus.Blocked, blocker, CanQueue: canRetryFailed, CanPause: !isPrerequisiteBlocked,
                CanCancel: true, IsRunning: isRunning);
    }

    private async Task<IReadOnlyList<IssueDefinition>?> CurrentTaskDefinitionsAsync(RepositoryIdentity project, TaskDefinition task,
        TaskProjectData data, bool requireExactVersion, CancellationToken cancellationToken,
        IReadOnlyList<ManagedIssue>? cachedIssues = null)
    {
        if (managedIssues is null)
        {
            return null;
        }

        var issues = cachedIssues ?? await managedIssues.ReadAsync(project, cancellationToken).ConfigureAwait(false);
        var definitions = new List<IssueDefinition>();
        foreach (var source in task.Sources)
        {
            var issue = issues.SingleOrDefault(item => item.Source.Issue.Id == source.Source.IssueId);
            if (source.Definition is null && issue?.Current is { Provenance: { Imported: true, Discussion: null, }, })
            {
                issue = await managedIssues.ReadDetailAsync(project, issue.Id, cancellationToken).ConfigureAwait(false);
            }

            if (issue?.Current is not { } definition || issue.IsStale || definition.Source != source.Source)
            {
                throw new InvalidOperationException("A source Issue Definition is missing, stale, or requires clarification.");
            }

            var inventory = data.Inventories.Single(item => item.Source == source.Source);
            if (!IssueDefinitionPlanning.SameRequirements(inventory, definition))
            {
                throw new InvalidOperationException("The Issue Definition requirements changed. Reconcile the affected Task coverage.");
            }

            if (requireExactVersion && (source.Definition is { } reference
                    ? reference != IssueDefinitionPlanning.Reference(definition) : !definition.Provenance.Imported))
            {
                throw new InvalidOperationException("The Issue Definition revision changed. Review and approve a Task revision.");
            }

            definitions.Add(definition);
        }

        return definitions;
    }

    private static NativeIssueDiscussion[]? Discussions(IReadOnlyList<IssueDefinition>? definitions)
    {
        return definitions?.Select(item => item.Provenance.Discussion).OfType<NativeIssueDiscussion>().ToArray();
    }

    private static void RequireCurrentTarget(PreparedTask task, TaskBranchContext target)
    {
        if (task.Current.IsManual || target.Revision == task.Current.PlanningRevision)
        {
            return;
        }

        throw new InvalidOperationException("The Task's target planning revision changed. Reconcile the existing definition.");
    }

    public async Task RefreshOpenDeliveriesAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (workflowCoordinator is null)
        {
            return;
        }

        var location = ProjectLocation(workspace.State, project);
        await workflowCoordinator.ReconcileOpenPullRequestsAsync(
            location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
    }

#pragma warning disable RCS1231
    public async Task DecideDeliveryAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        Guid requestId, string? requestedChanges, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var task = claim.Data.Tasks.Single(item => item.Id == id);
            if (task.IsArchived || task.DeliveryApprovalRequired != true || task.LastControlAction != TaskControlAction.Start
                || task.Delivery is not { DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, } delivery
                || delivery.ApprovalRequestId != requestId || delivery.ApprovalDefinitionRevision != task.Current.Revision)
            {
                throw new InvalidOperationException("This decision has expired. Refresh Delivery to see the current candidate.");
            }

            if (requestedChanges is not null)
            {
                requestedChanges = string.Join("\n\n", new[] { delivery.PendingFeedback, requestedChanges, }
                    .Where(item => !string.IsNullOrWhiteSpace(item)));
                ArgumentException.ThrowIfNullOrWhiteSpace(requestedChanges);
                var workflow = task.WorkflowRevisions!.Last(item => item.DefinitionRevision == task.Current.Revision);
                var review = workflow.Stages.Single(stage => stage.Kind == TaskWorkflowStageKind.Review);
                var now = time.GetUtcNow();
                var feedback = new TaskWorkflowAttempt(review.Attempts.Count + 1, TaskWorkflowAttemptState.ChangesRequested,
                    TaskWorkflowActor.Human, now, now, delivery.LastCommitSha, requestedChanges.Trim(), []);
                var updated = TaskWorkflowStateStore.UpdateStageInRevision(workflow, review.Id,
                    stage => stage with { Attempts = [.. stage.Attempts, feedback,], });
                task = TaskWorkflowStateStore.ReplaceWorkflowRevision(task, updated);
            }

            var next = delivery with
            {
                DeliveryPhase = requestedChanges is null ? TaskDeliveryPhases.APPROVED : TaskDeliveryPhases.IN_PROGRESS,
                ApprovalRequestId = requestedChanges is null ? requestId : null,
                PendingFeedback = null,
                FeedbackIds = null,
                FeedbackNotes = null,
                FeedbackImages = requestedChanges is null ? null : delivery.FeedbackImages,
                ApprovedCommitSha = requestedChanges is null ? delivery.LastCommitSha : null,
                Artifacts = requestedChanges is null ? delivery.Artifacts : null,
                State = "InProgress",
                StatusMessage = requestedChanges is null ? "Approved for delivery" : "Changes requested",
                UpdatedAt = time.GetUtcNow(),
            };
            await TaskWorkflowStateStore.CommitTaskAsync(claim, task with { Delivery = next, }, cancellationToken)
                .ConfigureAwait(false);
        }

        if (workflowCoordinator is null)
        {
            return;
        }

        await workflowCoordinator.WaitForIdleAsync(location.ProjectStateId, id, cancellationToken).ConfigureAwait(false);
        workflowCoordinator.NotifyWorkflowChanged(location.ProjectStateId, project, id, message: "Delivery decision recorded.");
        await workflowCoordinator.StartOrResumeAsync(root, location.ProjectStateId, project, id, ValidateTaskAsync, cancellationToken)
            .ConfigureAwait(false);
    }

#pragma warning disable RCS1231
    public async Task RespondToNeedsInputAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        int id,
        string guidance,
        CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(guidance);

        var (location, _) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var trimmedGuidance = guidance.Trim();
        var now = time.GetUtcNow();

        PreparedTask updatedTask;
        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var data = claim.Data;
            var task = data.Tasks.SingleOrDefault(item => item.Id == id)
                ?? throw new InvalidOperationException("The Task is no longer available.");
            if (task.IsArchived)
            {
                throw new InvalidOperationException("An archived Task cannot accept workflow input.");
            }

            if (task.Delivery?.DeliveryPhase == TaskDeliveryPhases.AWAITING_APPROVAL)
            {
                throw new InvalidOperationException("Use the current Delivery decision to request changes.");
            }

            var revisions = task.WorkflowRevisions?.ToList() ?? [];
            var rev = revisions.LastOrDefault(item => item.DefinitionRevision == task.Current.Revision)
                ?? revisions.LastOrDefault();
            if (rev is null)
            {
                var profile = DevAgents.Agents.Planning.TaskWorkflowProfileClassifier.InferDefault(task.Current);
                var planning = new TaskWorkflowStage(1, "Planning", TaskWorkflowStageKind.Planning, []);
                rev = new(1, task.Current.Revision, [planning,], [], profile);
                revisions.Add(rev);
            }

            var allStages = rev.Stages.Concat(rev.Slices.SelectMany(slice => slice.Stages)).ToArray();
            var needsInputStage = allStages
                .Where(stage => stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.NeedsInput)
                .OrderByDescending(stage => stage.Attempts[^1].FinishedAt ?? stage.Attempts[^1].StartedAt)
                .FirstOrDefault();

            if (needsInputStage?.Attempts[^1].Evidence.Any(item => item.RequiresExplicitRetry) == true
                && !string.Equals(trimmedGuidance, "Retry", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Use Retry when you are ready to resume this stage.");
            }

            var deliveryOnlyNeedsInput = needsInputStage is null
                && task.Delivery?.DeliveryPhase is TaskDeliveryPhases.MERGE_BLOCKED or TaskDeliveryPhases.CLOSED_UNMERGED;

            var targetStage = needsInputStage
                ?? (rev.Slices.Count > 0 && rev.Slices[^1].Stages.Count > 0 ? rev.Slices[^1].Stages[^1] : null)
                ?? (rev.Stages.Count > 0 ? rev.Stages[^1] : null);

            if (targetStage is not null)
            {
                var humanState = deliveryOnlyNeedsInput
                    ? TaskWorkflowAttemptState.Passed
                    : TaskWorkflowAttemptState.ChangesRequested;
                var humanAttempt = new TaskWorkflowAttempt(
                    targetStage.Attempts.Count + 1,
                    humanState,
                    TaskWorkflowActor.Human,
                    now,
                    now,
                    targetStage.Attempts.Count > 0 ? targetStage.Attempts[^1].CandidateRevision : null,
                    trimmedGuidance,
                    []);
                var updatedRev = TaskWorkflowStateStore.UpdateStageInRevision(
                    rev,
                    targetStage.Id,
                    stage => stage with { Attempts = [.. stage.Attempts, humanAttempt,], });
                rev = updatedRev;
                revisions = [.. revisions.Select(item => item.Revision == updatedRev.Revision ? updatedRev : item),];
            }

            var updatedDelivery = task.Delivery;
            if (updatedDelivery is not null && task.NeedsDeliveryInput)
            {
                updatedDelivery = updatedDelivery.DeliveryPhase switch
                {
                    TaskDeliveryPhases.CLOSED_UNMERGED => updatedDelivery with
                    {
                        PullRequestNumber = null,
                        PullRequestUrl = null,
                        IsDraft = true,
                        State = "InProgress",
                        DeliveryPhase = TaskDeliveryPhases.IN_PROGRESS,
                        IntegrationReworkCount = 0,
                        StatusMessage = "Resuming with owner guidance...",
                        UpdatedAt = now,
                    },
                    TaskDeliveryPhases.MERGE_BLOCKED => updatedDelivery with
                    {
                        DeliveryPhase = TaskDeliveryPhases.IN_PROGRESS,
                        IntegrationReworkCount = 0,
                        StatusMessage = "Retrying delivery with owner guidance...",
                        UpdatedAt = now,
                    },
                    _ => updatedDelivery with
                    {
                        DeliveryPhase = TaskDeliveryPhases.CONFLICT_REWORK,
                        IntegrationReworkCount = 0,
                        StatusMessage = "Resuming conflict resolution with owner guidance...",
                        UpdatedAt = now,
                    },
                };
            }

            var order = task.QueueOrder ?? (data.Tasks.Max(item => item.QueueOrder) ?? 0) + 1;
            var baseTask = task.LastControlAction == TaskControlAction.Start
                ? task
                : StartTask(task, project);
            updatedTask = baseTask with
            {
                QueueOrder = order,
                WorkflowRevisions = revisions,
                Delivery = updatedDelivery,
            };
            var updatedTasks = data.Tasks.Select(item => item.Id == id ? updatedTask : item).ToArray();
            await claim.CommitAsync(data with { Tasks = updatedTasks, }, cancellationToken).ConfigureAwait(false);
        }

        if (workflowCoordinator is null)
        {
            return;
        }

        workflowCoordinator.NotifyWorkflowChanged(
            location.ProjectStateId,
            project,
            id,
            message: trimmedGuidance);
        await workflowCoordinator.StartOrResumeAsync(
            root,
            location.ProjectStateId,
            project,
            id,
            ValidateTaskAsync,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ReconcileAfterRestartAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var state = workspace.State;
        if (string.IsNullOrWhiteSpace(state.Root)
            || state.Projects.All(item => item.Registration.Identity != project))
        {
            return;
        }

        var location = ProjectLocation(state, project);
        var data = await store.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        if (data.Tasks.Count == 0)
        {
            return;
        }

        var now = time.GetUtcNow();
        var activeRecoveryKeys = new HashSet<string>(StringComparer.Ordinal);
        var notifications = new List<(PreparedTask Task, string Stage, bool NeedsAttention)>();
        var recovery = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using (recovery.ConfigureAwait(false))
        {
            data = recovery.Data;
            var updatedTasks = new List<PreparedTask>(data.Tasks.Count);
            var changed = false;

            foreach (var task in data.Tasks)
            {
                if (workflowCoordinator?.IsRunning(location.ProjectStateId, task.Id) == true)
                {
                    updatedTasks.Add(task);
                    continue;
                }

                if (!task.IsArchived
                    && task.Delivery is { } orphanedDelivery
                    && orphanedDelivery.DeliveryPhase is
                        TaskDeliveryPhases.QUEUED_FOR_INTEGRATION or TaskDeliveryPhases.INTEGRATING)
                {
                    var interruptedDeliveryTask = task with
                    {
                        Delivery = orphanedDelivery with
                        {
                            DeliveryPhase = TaskDeliveryPhases.MERGE_BLOCKED,
                            StatusMessage = "Delivery was interrupted when DevAgents restarted. Reply in Workflow to retry delivery.",
                            UpdatedAt = now,
                        },
                    };
                    updatedTasks.Add(interruptedDeliveryTask);
                    changed = true;
                    continue;
                }

                var latestRevision = task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
                var runningStage = latestRevision is null ? null
                    : AllStages(latestRevision).FirstOrDefault(stage =>
                        stage.Attempts.Count > 0 && stage.Attempts[^1].State == TaskWorkflowAttemptState.Running);
                if (runningStage is null)
                {
                    updatedTasks.Add(task);
                    continue;
                }

                var interruptedCount = runningStage.Attempts.Count(attempt =>
                    attempt.State is TaskWorkflowAttemptState.Interrupted or TaskWorkflowAttemptState.Failed);
                var needsAttention = task.LastControlAction == TaskControlAction.Pause || interruptedCount >= 2;
                updatedTasks.Add(MarkRunningAttemptInterrupted(task, runningStage.Id, now, needsAttention
                    ? "Interrupted by application restart after exceeding automatic recovery retries."
                    : "Interrupted by application restart; stage checkpoint ready to resume."));
                notifications.Add((task, runningStage.Title, needsAttention));
                changed = true;
            }

            if (changed)
            {
                await recovery.CommitAsync(data with { Tasks = updatedTasks.ToArray(), }, cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var (task, stage, needsAttention) in notifications)
        {
            var key = $"restart-recovery:{location.ProjectStateId}:{task.Id}";
            if (needsAttention)
            {
                activeRecoveryKeys.Add(key);
            }

            var target = AgentActivityPublisher.CreateTarget(state, project, location.ProjectStateId,
                ProjectObjectKind.Task, task.Id, openChat: needsAttention);
            await AgentActivityPublisher.TryPublishAsync(
                activity,
                AgentActivityRole.Coordinator,
                needsAttention ? AgentActivityEventKind.TaskRecoveryNeedsAttention : AgentActivityEventKind.TaskResumedAfterRestart,
                needsAttention ? AgentActivityAttention.ActionRequired : AgentActivityAttention.Informational,
                target,
                time,
                replacementKey: key,
                subjectTitle: task.Current.Title,
                detail: stage,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (workflowCoordinator is not null)
        {
            await RecoverQueuedStartsAsync(state.Root, location, project, data, cancellationToken).ConfigureAwait(false);
            try
            {
                await workflowCoordinator.ReconcileOpenPullRequestsAsync(
                    location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                // Best-effort PR reconciliation during startup; manual Refresh remains available.
            }
        }

        if (activity is null)
        {
            return;
        }

        await activity.ReconcileActiveAttentionAsync($"restart-recovery:{location.ProjectStateId}:", activeRecoveryKeys,
            cancellationToken).ConfigureAwait(false);
        var activePrepKeys = data.Preparations
            .Where(prep => prep.Status is PreparationStatus.NeedsInput or PreparationStatus.Failed
                || prep.TaskIds.Any(id => data.Tasks.FirstOrDefault(t => t.Id == id) is
                {
                    IsArchived: false,
                    Current.ConfirmationItems.Count: > 0,
                }))
            .Select(prep => $"prep-needs-input:{location.ProjectStateId}:{prep.Id}")
            .ToHashSet(StringComparer.Ordinal);
        await activity.ReconcileActiveAttentionAsync($"prep-needs-input:{location.ProjectStateId}:", activePrepKeys,
            cancellationToken).ConfigureAwait(false);
        var activeValidationKeys = data.Tasks
            .Where(task => !task.IsArchived && task.Current.ConfirmationItems is { Count: > 0, })
            .Select(task => $"task-validation:{location.ProjectStateId}:{task.Id}")
            .ToHashSet(StringComparer.Ordinal);
        await activity.ReconcileActiveAttentionAsync($"task-validation:{location.ProjectStateId}:", activeValidationKeys,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task RecoverQueuedStartsAsync(string root, (Guid WorkspaceId, Guid ProjectStateId, string Checkout) location,
        RepositoryIdentity project, TaskProjectData data, CancellationToken cancellationToken)
    {
        var executor = workflowCoordinator!;
        var candidates = data.Tasks.Where(task => IsPendingStart(task, data.Tasks)
            && !executor.IsRunning(location.ProjectStateId, task.Id)).OrderBy(task => task.QueueOrder).ToArray();
        if (candidates.Length == 0)
        {
            return;
        }

        string? issueError = null;
        if (candidates.Any(task => task.Current.Sources.Count > 0))
        {
            try
            {
                await workspace.EnsureTaskIssuesFreshAsync(location.ProjectStateId, project, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
            {
                issueError = exception.Message;
            }
        }

        foreach (var task in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskOverview overview;
            try
            {
                overview = await OverviewAsync(location, project, task, data, null,
                    task.Current.Sources.Count > 0 ? issueError : null, null, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException && !cancellationToken.IsCancellationRequested)
            {
                overview = new(task, PreparedTaskStatus.Blocked, exception.Message);
            }

            // Recheck the saved Start after remote reads. A concurrent pause, edit or dispatch takes precedence.
            var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
            await using (claim.ConfigureAwait(false))
            {
                if (!WorkspacePaths.SamePath(root, workspace.State.Root) || ProjectLocation(workspace.State, project) != location)
                {
                    return;
                }

                var current = claim.Data.Tasks.SingleOrDefault(item => item.Id == task.Id);
                if (current is null || current.ControlHistory?[^1] != task.ControlHistory![^1]
                    || !IsPendingStart(current, claim.Data.Tasks) || executor.IsRunning(location.ProjectStateId, task.Id))
                {
                    continue;
                }

                if (overview.Blocker is { } reason)
                {
                    await TaskWorkflowStateStore.RecordStartupFailureAsync(claim, current, time.GetUtcNow(), reason)
                        .ConfigureAwait(false);
                }
            }

            if (overview.Blocker is { } blocker)
            {
                executor.NotifyWorkflowChanged(location.ProjectStateId, project, task.Id, "Task Completeness Validation", blocker);
            }
            else if (overview.Status == PreparedTaskStatus.Ready)
            {
                await executor.StartOrResumeAsync(root, location.ProjectStateId, project, task.Id, ValidateTaskAsync,
                    cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static bool IsPendingStart(PreparedTask task, IReadOnlyList<PreparedTask> tasks)
    {
        if (task.IsArchived || task.QueueOrder is null || task.Delivery is not null
            || task.Current.ConfirmationItems is { Count: > 0, }
            || task.ControlHistory is not [.., { Action: TaskControlAction.Start, } start,]
            || start.DefinitionRevision != task.Current.Revision
            || TaskPrerequisiteState.Evaluate(task, tasks).HasBlockingPrerequisites)
        {
            return false;
        }

        // Only recover a start that never reached an attempt. Interrupted work and retries require explicit control.
        return task.WorkflowRevisions?.Where(item => item.DefinitionRevision == start.DefinitionRevision)
            .SelectMany(AllStages).SelectMany(stage => stage.Attempts)
            .Any(attempt => attempt.FinishedAt is null || attempt.FinishedAt >= start.At) != true;
    }

    private static IEnumerable<TaskWorkflowStage> AllStages(TaskWorkflowRevision revision)
    {
        return revision.Stages.Concat(revision.Slices.SelectMany(slice => slice.Stages));
    }

    private static PreparedTask MarkRunningAttemptInterrupted(PreparedTask task, int stageId, DateTimeOffset now, string summary)
    {
        var revisions = task.WorkflowRevisions;
        if (revisions is not { Count: > 0, })
        {
            return task;
        }

        var latest = revisions[^1];
        TaskWorkflowStage UpdateStage(TaskWorkflowStage stage)
        {
            if (stage.Id != stageId || stage.Attempts.Count == 0)
            {
                return stage;
            }

            var last = stage.Attempts[^1];
            if (last.State != TaskWorkflowAttemptState.Running)
            {
                return stage;
            }

            var updatedAttempt = last with
            {
                State = TaskWorkflowAttemptState.Interrupted,
                FinishedAt = now,
                Summary = string.IsNullOrWhiteSpace(last.Summary) ? summary : last.Summary,
            };
            return stage with { Attempts = [.. stage.Attempts.Take(stage.Attempts.Count - 1), updatedAttempt,], };
        }

        var nextRevision = latest with
        {
            Revision = checked(latest.Revision + 1),
            Stages = latest.Stages.Select(UpdateStage).ToArray(),
            Slices = latest.Slices.Select(slice => slice with { Stages = slice.Stages.Select(UpdateStage).ToArray(), }).ToArray(),
        };
        return task with { WorkflowRevisions = [.. revisions, nextRevision,], };
    }

    public async Task<PreparedTask> CreateManualTaskAsync(
        string root,
        Guid projectStateId,
        RepositoryIdentity project,
        TaskCreateRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        var (location, registration) = await ResolveLocalProjectLocationAsync(root, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var targetBranch = string.IsNullOrWhiteSpace(request.TargetBranch)
            ? registration.LastKnownDefaultBranch
            : request.TargetBranch.Trim();
        var planningRevision = "manual-draft";
        TaskWorkspaceContext? context = null;
        if (request.LinkedIssues is { Count: > 0, } linked)
        {
            var activeLocation = ProjectLocation(workspace.State, project);
            if (activeLocation.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
            {
                throw new InvalidOperationException("The selected Project changed. Reopen the Project before creating a Task.");
            }

            context = await workspace.CaptureTaskContextAsync(project, linked, cancellationToken, targetBranch).ConfigureAwait(false);
            if ((context.WorkspaceId, context.Registration.ProjectStateId, context.WorkingDirectory) != activeLocation)
            {
                throw new InvalidOperationException("The selected Workspace changed.");
            }

            if (!string.IsNullOrWhiteSpace(context.Target.Revision))
            {
                planningRevision = context.Target.Revision;
            }
        }

        var draft = new TaskDefinition(
            1,
            string.IsNullOrWhiteSpace(request.Kind) ? "Development" : request.Kind.Trim(),
            string.IsNullOrWhiteSpace(request.Title) ? "Untitled Task" : request.Title.Trim(),
            request.Objective?.Trim() ?? "",
            request.Context?.Trim() ?? "",
            request.Scope?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray()
                ?? Array.Empty<string>(),
            request.Constraints?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToArray()
                ?? Array.Empty<string>(),
            request.AcceptanceCriteria?.ToArray() ?? Array.Empty<TaskCriterion>(),
            targetBranch,
            planningRevision,
            [],
            [],
            request.Deliverable?.Trim() ?? "",
            request.DeliveryMode,
            IsManual: true,
            WorktreeBranch: string.IsNullOrWhiteSpace(request.WorktreeBranch) ? null : request.WorktreeBranch.Trim());
        var validation = TaskCompletenessEvaluator.EvaluateDeterministic(draft);
        if (!validation.IsComplete)
        {
            draft = draft with { ConfirmationItems = validation.Issues, };
        }

        var claim = await store.BeginUnitOfWorkAsync(location.ProjectStateId, project, location.Checkout, cancellationToken)
            .ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var scope = new ChatContext(location.ProjectStateId, project);
        var contextDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{project.RepositoryId}|{targetBranch}|{planningRevision}")));
        if (context is not null)
        {
            await workspace.CommitTaskContextAsync(context,
                new Dictionary<string, string>(StringComparer.Ordinal) { [targetBranch] = planningRevision, },
                cancellation => claim.AdmitAsync(VerifiedTaskAdmission.CreateManualTask(
                    claim.Data, draft, scope, contextDigest, time.GetUtcNow()), cancellation),
                cancellationToken, null).ConfigureAwait(false);
        }
        else
        {
            await claim.AdmitAsync(VerifiedTaskAdmission.CreateManualTask(
                claim.Data, draft, scope, contextDigest, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        }

        return claim.Data.Tasks[^1];
    }
}