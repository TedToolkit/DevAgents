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
    ITaskProjectStore taskStore, TaskPreviewStore previews, TimeProvider time) : ITaskService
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
        var registration = CurrentProject(project).Registration;
        var admitted = await admittedTasks.ReadAsync(project, cancellationToken).ConfigureAwait(false);
        var sample = previews.ReadForDisplay(registration.ProjectStateId, project,
            admitted.Tasks.Select(item => item.Task.Id).DefaultIfEmpty().Max());
        return new([.. admitted.Tasks, .. sample.Tasks,], [.. admitted.Preparations, .. sample.Preparations,],
            admitted.IssueSnapshots.Concat(sample.IssueSnapshots).DistinctBy(item => item.Reference).ToArray(),
            TaskPreviewStore.MergeInventories(admitted.Inventories, sample.Inventories));
    }

    public async Task<TaskPreparation> PrepareAsync(RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection,
        bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        cancellationToken.ThrowIfCancellationRequested();
        var (root, observation) = CurrentLocation(project);
        var highWater = await ReadHighWaterAsync(root, observation.Registration, cancellationToken).ConfigureAwait(false);
        return previews.Generate(observation.Registration, Select(observation, selection), queue, highWater, time.GetUtcNow());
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
        var highWater = await ReadHighWaterAsync(root, observation.Registration, cancellationToken).ConfigureAwait(false);
        return previews.Generate(observation.Registration, Select(observation, selection), queue, highWater, time.GetUtcNow());
    }

    public async Task<IReadOnlyList<TaskPreparation>> PrepareGroupedInWorkspaceAsync(string root, Guid projectStateId,
        RepositoryIdentity project, IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(selection);
        var observation = await FindProjectAsync(root, projectStateId, project, cancellationToken).ConfigureAwait(false);
        return await GenerateGroupedAsync(root, observation, selection, queue, cancellationToken).ConfigureAwait(false);
    }

    public Task EditDefinitionAsync(string root, Guid projectStateId, RepositoryIdentity project, int id, int expectedRevision,
        TaskDefinitionEdit edit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var registration = CurrentProject(project).Registration;
        if (registration.ProjectStateId != projectStateId || !string.Equals(root, workspace.State.Root,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The selected Project changed. Reopen the Task before editing.");
        }

        return previews.TryEdit(registration.ProjectStateId, project, id, expectedRevision, edit)
            ? Task.CompletedTask
            : admittedTasks.EditDefinitionAsync(root, projectStateId, project, id, expectedRevision, edit, cancellationToken);
    }

    public Task QueueAsync(RepositoryIdentity project, int id, CancellationToken cancellationToken)
    {
        return ControlAsync(project, id, TaskControlAction.Start, cancellationToken);
    }

    public Task ControlAsync(RepositoryIdentity project, int id, TaskControlAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var registration = CurrentProject(project).Registration;
        return previews.TryControl(registration.ProjectStateId, project, id, action, time.GetUtcNow())
            ? Task.CompletedTask : admittedTasks.ControlAsync(project, id, action, cancellationToken);
    }

    public Task ControlInWorkspaceAsync(string root, Guid projectStateId, RepositoryIdentity project, int id,
        TaskControlAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return previews.TryControl(projectStateId, project, id, action, time.GetUtcNow())
            ? Task.CompletedTask : admittedTasks.ControlInWorkspaceAsync(root, projectStateId, project, id, action, cancellationToken);
    }

    private async Task<IReadOnlyList<TaskPreparation>> GenerateGroupedAsync(string root, ProjectObservation observation,
        IReadOnlyList<TaskIssueSelection> selection, bool queue, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var highWater = await ReadHighWaterAsync(root, observation.Registration, cancellationToken).ConfigureAwait(false);
        return Select(observation, selection)
            .GroupBy(item => IssueTargetBranch.Resolve(item.Issue, observation.Registration.LastKnownDefaultBranch).Branch)
            .Select(group => previews.Generate(observation.Registration, group.ToArray(), queue, highWater, time.GetUtcNow())).ToArray();
    }

    private async Task<int> ReadHighWaterAsync(string root, ProjectRegistration project, CancellationToken cancellationToken)
    {
        var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
        var data = await taskStore.ReadAsync(project.ProjectStateId, project.Identity, checkout, cancellationToken).ConfigureAwait(false);
        return data.TaskHighWater;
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
        if (string.Equals(root, state.Root, OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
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