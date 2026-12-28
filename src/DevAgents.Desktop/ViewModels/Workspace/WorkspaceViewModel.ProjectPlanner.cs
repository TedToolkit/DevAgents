// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ProjectPlanner.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private ChatConversationKey _plannerKey;

    [ObservableProperty]
    public partial ProjectPlannerViewModel? ProjectPlanner { get; private set; }

    public bool ShowProjectPlanner
    {
        get
        {
            return DiscussionScope is not null && SelectedChatMode?.Id == ChatModeId.PlanProject && IsChatSessionActive;
        }
    }

    public bool CanEditProjectLocation
    {
        get
        {
            return !IsChatBusy && LatestChatMessage?.LaunchPlan?.ApprovedAt is null;
        }
    }

    private ChatMessage? LatestChatMessage
    {
        get
        {
            return ChatMessages.Count > 0 ? ChatMessages[^1] : null;
        }
    }

    public bool ShowProjectReview
    {
        get
        {
            return ShowProjectPlanner && LatestChatMessage?.LaunchPlan is not null;
        }
    }

    public bool HasProjectPlan
    {
        get
        {
            return ShowProjectPlanner && LatestChatMessage?.LaunchPlan is { } plan
                && plan.Destination == ProjectPlanner?.Destination;
        }
    }

    public bool CanConfirmProject
    {
        get
        {
            return ShowProjectReview && !IsChatBusy && string.IsNullOrWhiteSpace(Prompt)
                && ProjectPlanner?.Destination is not null && (LatestChatMessage?.LaunchPlan?.ApprovedAt is null || HasProjectPlan);
        }
    }

    public string ProjectApprovalDisabledReason
    {
        get
        {
            if (IsChatBusy)
            {
                return Localization.Disabled.ChatBusy;
            }

            return !string.IsNullOrWhiteSpace(Prompt) ? Localization.Chat.ReviseProjectFirst
                : ProjectPlanner?.Hint ?? Localization.Chat.ProjectChooseLocation;
        }
    }

    public string ProjectApprovalLabel
    {
        get
        {
            if (LatestChatMessage?.LaunchPlan is not { } plan || !HasProjectPlan)
            {
                return Localization.Chat.ReviewDestination;
            }

            if (plan.ApprovedAt is not null)
            {
                return Localization.Chat.ResumeProjectSetup + " · " + plan.FullName;
            }

            var label = plan.IsPrivate ? Localization.Chat.CreatePrivateProject : Localization.Chat.CreatePublicProject;
            return label + " · " + plan.FullName;
        }
    }

    private void RefreshProjectPlanner()
    {
        OnPropertyChanged(nameof(ShowProjectPlanner));
        OnPropertyChanged(nameof(ShowProjectReview));
        if (!ShowProjectPlanner || DiscussionScope is not { } scope)
        {
            _plannerKey = default;
            ProjectPlanner = null;
            return;
        }

        var key = CurrentConversationKey;
        if (_plannerKey == key)
        {
            return;
        }

        _plannerKey = key;
        if (_chatStore.ProjectPlanners.TryGetValue(key, out var saved))
        {
            ProjectPlanner = saved;
            return;
        }

        ProjectPlanner = null;
        _ = LoadProjectPlannerAsync(scope, key);
    }

    private async Task LoadProjectPlannerAsync(AggregateChatScope scope, ChatConversationKey key)
    {
        try
        {
            var choices = await _chat.GetProjectLocationsAsync(scope, CancellationToken.None).ConfigureAwait(true);
            if (key != CurrentConversationKey || !ShowProjectPlanner || _plannerKey != key)
            {
                return;
            }

            var location = LatestChatMessage?.LaunchPlan?.Destination;
            var form = new ProjectPlannerViewModel(scope, choices, location);
            _chatStore.ProjectPlanners[key] = form;
            ProjectPlanner = form;
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (DiscussionScope == scope)
            {
                _plannerKey = default;
                ChatDiagnostic = exception.Message;
            }
        }
    }

    partial void OnProjectPlannerChanged(ProjectPlannerViewModel? oldValue, ProjectPlannerViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnPlannerFieldChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnPlannerFieldChanged;
            _ = RefreshProjectGroupsAsync(newValue);
        }

        NotifyProjectDestinationChanged();
    }

    private void OnPlannerFieldChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ProjectPlannerViewModel.Account) && sender is ProjectPlannerViewModel form)
        {
            _ = RefreshProjectGroupsAsync(form);
        }

        if (args.PropertyName != nameof(ProjectPlannerViewModel.Destination))
        {
            return;
        }

        NotifyProjectDestinationChanged();
    }

    private async Task RefreshProjectGroupsAsync(ProjectPlannerViewModel form)
    {
        if (!form.CanChooseNamespace || form.Account is not { } account)
        {
            return;
        }

        try
        {
            var groups = await _chat.ListProjectGroupsAsync(account.Id, CancellationToken.None).ConfigureAwait(true);
            if (ProjectPlanner == form && form.Account == account)
            {
                form.SetNamespaces(groups, form.NamespacePath);
            }
        }
        catch (Exception exception) when (IsChatFailure(exception))
        {
            if (ProjectPlanner == form && form.Account == account)
            {
                ChatDiagnostic = exception.Message;
            }
        }
    }

    private void NotifyProjectDestinationChanged()
    {
        OnPropertyChanged(nameof(CanSendChat));
        OnPropertyChanged(nameof(SendChatDisabledReason));
        OnPropertyChanged(nameof(HasProjectPlan));
        OnPropertyChanged(nameof(ProjectApprovalLabel));
        OnPropertyChanged(nameof(CanConfirmProject));
        OnPropertyChanged(nameof(ProjectApprovalDisabledReason));
    }

    [RelayCommand]
    private async Task ConfirmProjectAsync(CancellationToken cancellationToken)
    {
        if (!CanConfirmProject || DiscussionScope is not { } scope || LatestChatMessage is not { } review
            || ProjectPlanner?.Destination is not { } destination)
        {
            return;
        }

        if (!HasProjectPlan)
        {
            await RunAggregateChatActionAsync(scope, token =>
                _chat.ReviewProjectDestinationAsync(scope, review.Id, destination, token), cancellationToken).ConfigureAwait(true);
            return;
        }

        await RunChatActionCoreAsync(token => _chat.ConfirmProjectAsync(scope, review.Id, token),
            OpenCreatedProject, cancellationToken).ConfigureAwait(true);
    }

    private void OpenCreatedProject(ProjectLaunchResult created)
    {
        if (_workspace.State.Root != created.Root)
        {
            return;
        }

        var project = _workspace.State.Projects.FirstOrDefault(item => item.Registration.Identity == created.Project);
        if (project is null)
        {
            return;
        }

        _chatStore.AggregateCache.Remove(CurrentConversationKey);
        _chatStore.ProjectPlanners.Remove(CurrentConversationKey);
        Browser.SelectedProjectTab = 0;
        Browser.SelectProjectCommand.Execute(project);
        SelectChatScope(new ChatContext(project.Registration.ProjectStateId, created.Project), false);
    }
}