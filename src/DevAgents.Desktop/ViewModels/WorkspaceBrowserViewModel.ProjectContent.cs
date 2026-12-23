// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.ProjectContent.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private void PublishCachedProjectContent()
    {
        if (_activeProjectPage is not { } page)
        {
            return;
        }

        ApplyProjectIssueOptions(page.Options);
        if (page.Tasks.Value is { } tasks)
        {
            ApplyTaskData(tasks);
        }

        ManagedIssues = page.ManagedIssues.Value ?? [];
        Reviews = page.Reviews.Value ?? [];
        if (SelectedProject is not { } project)
        {
            return;
        }

        IssueStatus = page.HasFilterResult ? "" : Localization.Issues.SyncPending;
        if (!page.HasFilterResult)
        {
            return;
        }

        UpdateIssueStatus(project);
    }

    private async Task ReadProjectContentAsync<T>(ProjectPageViewModel page, ProjectRegistration registration,
        ProjectPageViewModel.ReadSlot<T> slot, Func<Task<T>> read, bool reuse, Action<T> publish, Action<Exception> report)
        where T : class
    {
        var root = RootDirectory;
        var workspaceGeneration = _workspaceGeneration;
        var authorityVersion = page.AuthorityVersion;
        bool IsCurrentPage()
        {
            return ReferenceEquals(_activeProjectPage, page) && page.AuthorityVersion == authorityVersion
                && SameWorkspacePath(RootDirectory, root)
                && SelectedProject?.Registration.Identity == registration.Identity
                && SelectedProject.Registration.ProjectStateId == registration.ProjectStateId
                && SelectedProject.Registration.ConnectionId == registration.ConnectionId
                && SelectedProject.Registration.ConnectionAccountId == registration.ConnectionAccountId;
        }

        try
        {
            var result = await slot.ReadAsync(async () =>
            {
                RequireProjectReadScope(root, registration, workspaceGeneration);
                var data = await read().ConfigureAwait(false);
                RequireProjectReadScope(root, registration, workspaceGeneration);
                return data;
            }, reuse).ConfigureAwait(true);
            if (result is not null && IsCurrentPage())
            {
                publish(result);
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException)
        {
            if (IsCurrentPage() && workspaceGeneration == _workspaceGeneration)
            {
                report(exception);
            }
        }
    }

    private void RequireProjectReadScope(string? root, ProjectRegistration registration, long workspaceGeneration)
    {
        var state = _workspace.State;
        if (workspaceGeneration == Interlocked.Read(ref _workspaceGeneration) && SameWorkspacePath(state.Root, root)
            && state.Projects.Any(project => project.Registration.Identity == registration.Identity
                && project.Registration.ProjectStateId == registration.ProjectStateId
                && project.Registration.ConnectionId == registration.ConnectionId
                && project.Registration.ConnectionAccountId == registration.ConnectionAccountId))
        {
            return;
        }

        throw new OperationCanceledException("The Project content scope changed.");
    }
}