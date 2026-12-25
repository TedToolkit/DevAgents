// -----------------------------------------------------------------------
// <copyright file="SampleTaskService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Tasks;

/// <summary>Routes Prepare to local sample Tasks while preserving access to admitted Tasks.</summary>
public sealed class SampleTaskService(WorkspaceService workspace, TaskPreparationService admittedTasks,
    TaskPreviewStore previews, TimeProvider time) : ITaskService
{
    public bool IsPreview
    {
        get
        {
            return true;
        }
    }

    public async Task<TaskProjectView> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var (root, observation) = CurrentLocation(project);
        var registration = observation.Registration;
        var admitted = await admittedTasks.ReadAsync(project, cancellationToken).ConfigureAwait(false);
        var checkout = WorkspacePaths.Resolve(root, registration.CheckoutPath);
        var sample = await previews.ReadForDisplayAsync(registration.ProjectStateId, project, checkout,
            admitted.Tasks.Select(item => item.Task.Id).DefaultIfEmpty().Max(), cancellationToken).ConfigureAwait(false);
        return new([.. admitted.Tasks, .. sample.Tasks,], [.. admitted.Preparations, .. sample.Preparations,],
            admitted.IssueSnapshots.Concat(sample.IssueSnapshots).DistinctBy(item => item.Reference).ToArray(),
            TaskPreviewStore.MergeInventories(admitted.Inventories, sample.Inventories));
    }

    public Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        cancellationToken.ThrowIfCancellationRequested();
        var (root, observation) = CurrentLocation(project);
        return previews.GenerateAsync(observation.Registration, Select(observation, selection), queue,
            WorkspacePaths.Resolve(root, observation.Registration.CheckoutPath), time.GetUtcNow(), cancellationToken);
    }

    public Task<IReadOnlyList<TaskPreparation>> PrepareGroupedAsync(RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var (root, observation) = CurrentLocation(project);
        return GenerateGroupedAsync(root, observation, selection, queue, cancellationToken);
    }

    public async Task<TaskPreparation> PrepareInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var observation = await FindProjectAsync(root, projectStateId, project, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return await previews.GenerateAsync(observation.Registration, Select(observation, selection), queue,
            WorkspacePaths.Resolve(root, observation.Registration.CheckoutPath), time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedInWorkspaceAsync(string root, Guid projectStateId,
        RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var observation = await FindProjectAsync(root, projectStateId, project, cancellationToken).ConfigureAwait(false);
        return await GenerateGroupedAsync(root, observation, selection, queue, cancellationToken).ConfigureAwait(false);
    }

    public async Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
        TaskDefinitionEdit edit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (id > 0)
        {
            await admittedTasks.EditDefinitionAsync(root, projectStateId, project, id, expectedRevision, edit, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var registration = CurrentProject(project).Registration;
        if (registration.ProjectStateId != projectStateId || !WorkspacePaths.SamePath(root, workspace.State.Root))
        {
            throw new InvalidOperationException("The selected Project changed. Reopen the Task before editing.");
        }

        var checkout = WorkspacePaths.Resolve(root, registration.CheckoutPath);
        if (await previews.TryEditAsync(projectStateId, project, checkout, id, expectedRevision, edit, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        throw new InvalidOperationException("The selected sample Task no longer exists.");
    }

    public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
    {
        return ControlAsync(project, id, TaskControlAction.Start, cancellationToken);
    }

    public async Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
    {
        var (root, observation) = CurrentLocation(project);
        await ControlInWorkspaceAsync(root, observation.Registration.ProjectStateId, project, id, action, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken)
    {
        if (id > 0)
        {
            await admittedTasks.ControlInWorkspaceAsync(root, projectStateId, project, id, action, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var observation = await FindProjectAsync(root, projectStateId, project, cancellationToken).ConfigureAwait(false);
        var checkout = WorkspacePaths.Resolve(root, observation.Registration.CheckoutPath);
        if (await previews.TryControlAsync(projectStateId, project, checkout, id, action, time.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        throw new InvalidOperationException("The selected sample Task no longer exists.");
    }

    public Task<PreparedTask> CreateManualTaskAsync(string root, Guid projectStateId, RepositoryIdentity project,
        TaskCreateRequest request, CancellationToken cancellationToken)
    {
        return admittedTasks.CreateManualTaskAsync(root, projectStateId, project, request, cancellationToken);
    }

    public Task<TaskFieldSuggestion> SuggestTaskFieldFixAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        string affectedArea, CancellationToken cancellationToken)
    {
        return admittedTasks.SuggestTaskFieldFixAsync(root, projectStateId, project, id, affectedArea, cancellationToken);
    }

    private async Task<IReadOnlyList<TaskPreparation>> GenerateGroupedAsync(string root, ProjectObservation observation,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var registration = observation.Registration;
        var checkout = WorkspacePaths.Resolve(root, registration.CheckoutPath);
        var results = new List<TaskPreparation>();
        foreach (var group in Select(observation, selection)
            .GroupBy(item => IssueTargetBranch.Resolve(item.Issue, registration.LastKnownDefaultBranch).Branch))
        {
            var prepared = await previews.GenerateAsync(registration, group.ToArray(), queue, checkout, time.GetUtcNow(),
                cancellationToken).ConfigureAwait(false);
            results.Add(prepared);
        }

        return results;
    }

    private ProjectObservation CurrentProject(RepositoryIdentity project)
    {
        return workspace.State.Projects.SingleOrDefault(item => item.Registration.Identity == project)
            ?? throw new InvalidOperationException("The selected Project is no longer available.");
    }

    private (string Root, ProjectObservation Observation) CurrentLocation(RepositoryIdentity project)
    {
        var state = workspace.State;
        return (state.Root ?? throw new InvalidOperationException("Select a Workspace."),
            state.Projects.SingleOrDefault(item => item.Registration.Identity == project)
            ?? throw new InvalidOperationException("The selected Project is no longer available."));
    }

    private async Task<ProjectObservation> FindProjectAsync(string root, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var state = workspace.State;
        if (WorkspacePaths.SamePath(root, state.Root))
        {
            return RequireProject(state.Projects, projectStateId, project);
        }

        var catalog = await workspace.ReadCatalogPreviewAsync(root, cancellationToken).ConfigureAwait(false);
        return RequireProject(catalog.Projects.Select(item => item.Project), projectStateId, project);
    }

    private static ProjectObservation RequireProject(IEnumerable<ProjectObservation> projects, Guid projectStateId,
        RepositoryIdentity project)
    {
        return projects.SingleOrDefault(item => item.Registration.Identity == project && item.Registration.ProjectStateId == projectStateId)
            ?? throw new InvalidOperationException("The selected Project is no longer available.");
    }

    private static ObservedIssue[] Select(ProjectObservation observation, IReadOnlyList<TaskIssueSelection> selection)
    {
        if (selection.Count == 0)
        {
            throw new ArgumentException("Select at least one Issue to prepare.", nameof(selection));
        }

        return selection.DistinctBy(item => item.IssueId).Select(item =>
            observation.Issues.Issues.FirstOrDefault(issue => issue.Reference == item)
            ?? observation.Issues.Issues.FirstOrDefault(issue => issue.Issue.Id == item.IssueId)
            ?? throw new InvalidOperationException("The selected Issue is no longer available.")).ToArray();
    }
}