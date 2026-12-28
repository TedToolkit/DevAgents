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

    public bool CanReviewDestination
    {
        get
        {
            return CanEditProjectLocation && ProjectPlanner?.Destination is not null;
        }
    }

    public bool HasRevisedDestination
    {
        get
        {
            return ShowProjectPlanner && LatestChatMessage?.LaunchPlan is { ApprovedAt: null, } plan
                && plan.Destination != ProjectPlanner?.Destination;
        }
    }

    private void RefreshProjectPlanner()
    {
        OnPropertyChanged(nameof(ShowProjectPlanner));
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
        OnPropertyChanged(nameof(HasRevisedDestination));
        OnPropertyChanged(nameof(CanEditProjectLocation));
        OnPropertyChanged(nameof(CanReviewDestination));
    }

    [RelayCommand]
    private async Task ReviewDestinationAsync(CancellationToken cancellationToken)
    {
        if (!HasRevisedDestination || ProjectPlanner?.Destination is not { } destination || DiscussionScope is not { } scope
            || LatestChatMessage is not { } review || IsChatBusy)
        {
            return;
        }

        await RunAggregateChatActionAsync(scope, token =>
            _chat.ReviewProjectDestinationAsync(scope, review.Id, destination, token), cancellationToken).ConfigureAwait(true);
    }
}