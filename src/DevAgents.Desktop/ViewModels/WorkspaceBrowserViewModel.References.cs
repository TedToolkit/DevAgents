// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.References.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenObjectReference))]
    public partial string ObjectReferenceText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenObjectReference))]
    public partial bool ObjectReferenceBusy { get; set; }

    [ObservableProperty]
    public partial string ObjectReferenceDiagnostic { get; set; } = "";

    public bool HasObjectReferenceNavigation
    {
        get
        {
            return _projectObjectResolver is not null && IsOpen;
        }
    }

    public bool CanOpenObjectReference
    {
        get
        {
            return HasObjectReferenceNavigation && !ObjectReferenceBusy && !string.IsNullOrWhiteSpace(ObjectReferenceText);
        }
    }

    [RelayCommand]
    private async Task OpenObjectReferenceAsync(CancellationToken cancellationToken)
    {
        if (!CanOpenObjectReference || _projectObjectResolver is null)
        {
            return;
        }

        var root = RootDirectory;
        var generation = _workspaceGeneration;
        var context = SelectedProject?.Registration.Identity;
        ObjectReferenceBusy = true;
        ObjectReferenceDiagnostic = "";
        try
        {
            var resolved = await _projectObjectResolver.ResolveAsync(ObjectReferenceText.Trim(), context, cancellationToken)
                .ConfigureAwait(true);
            if (RootDirectory != root || generation != _workspaceGeneration || SelectedProject?.Registration.Identity != context)
            {
                return;
            }

            var project = _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == resolved.Project
                && item.Registration.ProjectStateId == resolved.ProjectStateId)
                ?? throw new InvalidOperationException(Localization.References.ReferenceChanged);

            SelectProject(project);
            if (!HasConnectedProject)
            {
                ObjectReferenceDiagnostic = Localization.Workspace.SelectConnection;
                return;
            }

            var opened = resolved.Reference.Kind switch
            {
                ProjectObjectKind.Issue => await NavigateToManagedIssueAsync(resolved.Reference.Number).ConfigureAwait(true),
                ProjectObjectKind.Task => await NavigateToResolvedTaskAsync(resolved.Reference.Number).ConfigureAwait(true),
                ProjectObjectKind.Review => await NavigateToReviewAsync(resolved.Reference.Number).ConfigureAwait(true),
                _ => false,
            };

            if (RootDirectory == root && generation == _workspaceGeneration && !opened)
            {
                ObjectReferenceDiagnostic = Localization.References.ReferenceChanged;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException or InvalidDataException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or HttpRequestException)
        {
            if (RootDirectory == root && generation == _workspaceGeneration)
            {
                ObjectReferenceDiagnostic = exception.Message;
            }
        }
        finally
        {
            ObjectReferenceBusy = false;
        }
    }

    private async Task<bool> NavigateToResolvedTaskAsync(int id)
    {
        var registration = SelectedProject?.Registration;
        var root = RootDirectory;
        await LoadTaskDataAsync().ConfigureAwait(true);
        if (registration is null || !SamePresentationScope(root, registration.Identity)
            || SelectedProject?.Registration.ProjectStateId != registration.ProjectStateId
            || ProjectTasks.FirstOrDefault(item => item.Task.Id == id) is not { } task)
        {
            return false;
        }

        CloseIssueDetail();
        SelectedPreparation = null;
        TaskSearch = "";
        SelectedProjectTab = 1;
        SelectedTask = task;
        return true;
    }
}