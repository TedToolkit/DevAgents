// -----------------------------------------------------------------------
// <copyright file="MainWindow.ChatAndActivity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

using SukiUI.Controls;
using SukiUI.Dialogs;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private void OnChatChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (sender is not WorkspaceViewModel model)
        {
            return;
        }

        if (args.PropertyName is nameof(WorkspaceViewModel.ChatScope) or nameof(WorkspaceViewModel.DiscussionScope))
        {
            CloseChatImage();
            SetChatEditorExpanded(false);
            _lastPendingDecision = null;
            _followChatBottom = true;
            model.ShowJumpToLatestChat = false;
            ScrollChatToBottom();
            return;
        }

        if ((args.PropertyName == nameof(WorkspaceViewModel.ShowChat) && !model.ShowChat)
            || (args.PropertyName == nameof(WorkspaceViewModel.IsChatSessionActive) && !model.IsChatSessionActive)
            || (args.PropertyName == nameof(WorkspaceViewModel.IsSendingChat) && model.IsSendingChat))
        {
            CloseChatImage();
            SetChatEditorExpanded(false);
        }

        if (args.PropertyName == nameof(WorkspaceViewModel.IsChatSessionActive)
            && model.IsChatSessionActive && !model.IsCurrentConversationWaiting)
        {
            Dispatcher.UIThread.Post(() => ChatPromptBox.Focus(), DispatcherPriority.Input);
            return;
        }

        if (args.PropertyName is nameof(WorkspaceViewModel.VisibleChatMessages)
            or nameof(WorkspaceViewModel.IsCurrentConversationWaiting)
            or nameof(WorkspaceViewModel.ActiveChatQuestionCard))
        {
            if (_followChatBottom)
            {
                ScrollChatToBottom();
            }
            else if (args.PropertyName == nameof(WorkspaceViewModel.VisibleChatMessages) && model.VisibleChatMessages.Count > 0)
            {
                model.ShowJumpToLatestChat = true;
            }

            return;
        }

        if (args.PropertyName != nameof(WorkspaceViewModel.ChatDecisions)
            || model.ChatDecisions.FirstOrDefault(item => item.CanDecide)?.Decision is not { } pending
            || _lastPendingDecision == (pending.Id, pending.Revision))
        {
            return;
        }

        _lastPendingDecision = (pending.Id, pending.Revision);
        ChatPanelScroll.ScrollToHome();
    }

    private void ChatScrollChanged(object? sender, ScrollChangedEventArgs args)
    {
        var maxOffset = Math.Max(0, ChatPanelScroll.Extent.Height - ChatPanelScroll.Viewport.Height);
        _followChatBottom = ChatPanelScroll.Offset.Y >= maxOffset - 24;
        if (!_followChatBottom || DataContext is not WorkspaceViewModel { ShowJumpToLatestChat: true, } model)
        {
            return;
        }

        model.ShowJumpToLatestChat = false;
    }

    private void JumpToLatestChatClicked(object? sender, RoutedEventArgs args)
    {
        _followChatBottom = true;
        if (DataContext is WorkspaceViewModel model)
        {
            model.ShowJumpToLatestChat = false;
        }

        ScrollChatToBottom();
    }

    private void ChatPromptBoxKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel model
            || args.Key != Key.Enter || args.KeyModifiers != KeyModifiers.None
            || !model.SendChatCommand.CanExecute(null) || !model.CanSendChat)
        {
            return;
        }

        model.SendChatCommand.Execute(null);
        args.Handled = true;
    }

    private void ScrollChatToBottom()
    {
        Dispatcher.UIThread.Post(() => ChatPanelScroll.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void UsageFlyoutOpened(object? sender, EventArgs args)
    {
        // Present the last snapshot first. A closed popup must not start a delayed refresh.
        Dispatcher.UIThread.Post(() =>
        {
            if (sender is not WorkspaceFlyout { IsOpen: true, } || DataContext is not WorkspaceViewModel model)
            {
                return;
            }

            model.TryRefreshUsageOnPopupOpen();
        }, DispatcherPriority.Background);
    }

    private void UsagePreferenceTipOpening(object? sender, CancelRoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RuntimeUsagePopupRow { Preference: { } window, }, } button
            || DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        button.SetCurrentValue(ToolTip.TipProperty, model.GetUsagePreferenceTip(window));
    }

    private void ActivityButtonPointerEntered(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.SetActivityTickerHovered(true);
    }

    private void ActivityButtonPointerExited(object? sender, Avalonia.Input.PointerEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.SetActivityTickerHovered(false);
    }

    private void ActivityFlyoutOpening(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.VisibleActivityMessages.CollectionChanged -= OnVisibleActivityMessagesChanged;
        viewModel.VisibleActivityMessages.CollectionChanged += OnVisibleActivityMessagesChanged;
        viewModel.OpenActivityPopup();
        Dispatcher.UIThread.Post(() => AgentActivityScrollViewer.ScrollToEnd(), DispatcherPriority.Loaded);
    }

    private void OnVisibleActivityMessagesChanged(
        object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs notifyArgs)
    {
        if (notifyArgs.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add
            || notifyArgs.NewStartingIndex != 0)
        {
            return;
        }

        var priorExtent = AgentActivityScrollViewer.Extent.Height;
        var priorOffset = AgentActivityScrollViewer.Offset.Y;
        var wasAtBottom = priorOffset >= Math.Max(0, priorExtent - AgentActivityScrollViewer.Viewport.Height - 24);
        Dispatcher.UIThread.Post(() =>
        {
            if (wasAtBottom)
            {
                AgentActivityScrollViewer.ScrollToEnd();
                return;
            }

            var delta = AgentActivityScrollViewer.Extent.Height - priorExtent;
            if (delta <= 0)
            {
                return;
            }

            AgentActivityScrollViewer.Offset = new(AgentActivityScrollViewer.Offset.X, priorOffset + delta);
        }, DispatcherPriority.Loaded);
    }

    private void AgentSessionsFlyoutOpening(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.OpenAgentSessionsPopup();
    }

    private async void ActiveChatSessionClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ActiveChatSessionItem item, }
            || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        StatusBarAgentSessionsButton.Flyout?.Hide();
        await viewModel.OpenActiveChatSessionCommand.ExecuteAsync(item).ConfigureAwait(true);
    }

    private async void ActiveAgentWorkClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ActiveAgentWorkItem item, }
            || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        StatusBarAgentSessionsButton.Flyout?.Hide();
        await viewModel.OpenActiveAgentWorkCommand.ExecuteAsync(item).ConfigureAwait(true);
    }

    private void ActivityFlyoutClosed(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.VisibleActivityMessages.CollectionChanged -= OnVisibleActivityMessagesChanged;
        viewModel.CloseActivityPopup();
    }

    private async void ActivityMessageRowClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: AgentActivityItem item, }
            || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await viewModel.ActivateActivityMessageCommand.ExecuteAsync(item).ConfigureAwait(true);
        AgentActivityButton.Flyout?.Hide();
    }

    private void OpenSettingsFromUsageFlyout(object? sender, RoutedEventArgs args)
    {
        RuntimeUsageButton.Flyout?.Hide();
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.Ai);
    }

    private async void PreferProviderClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RuntimeUsagePopupSection section, } || DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        await model.TogglePreferredProviderAsync(section.Runtime).ConfigureAwait(true);
    }

    private void PreferUntilResetClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RuntimeUsagePopupRow { Preference: { } window, }, }
            || DataContext is not WorkspaceViewModel model || !model.PreferUntilResetCommand.CanExecute(window))
        {
            return;
        }

        model.PreferUntilResetCommand.Execute(window);
    }

    private void ReconnectFromUsageFlyout(object? sender, RoutedEventArgs args)
    {
        RuntimeUsageButton.Flyout?.Hide();
        if (sender is not Button { DataContext: RuntimeUsagePopupSection { ProfileId: { } profileId, CanReconnect: true, }, }
            || DataContext is not WorkspaceViewModel viewModel
            || !viewModel.ReconnectAiProfileCommand.CanExecute(profileId))
        {
            return;
        }

        viewModel.ReconnectAiProfileCommand.Execute(profileId);
    }

    private void UpdateStatusRightTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        args.Handled = true;
        ShowSettings(viewModel, RuntimeSettingsSection.General);
    }

    private async void UpdateStatusClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await viewModel.ActivateUpdateIndicatorCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private void OnRestartToUpdateRequested(object? sender, EventArgs args)
    {
        RequestExplicitExit();
    }

    private async void OnExternalUpdateUriRequested(object? sender, Uri uri)
    {
        _ = sender;
        await NavigationLinks.OpenExternalUriAsync(this, uri).ConfigureAwait(true);
    }

    private void TaskStatusSummaryItemClicked(object? sender, object? statusKey)
    {
        if (sender is null || DataContext is not WorkspaceViewModel viewModel || statusKey is not TaskDisplayStatus status)
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenTasksByStatusCommand.Execute(status);
    }

    private void TaskStatusActiveClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenActiveTasksCommand.Execute(null);
    }

    private void TaskStatusArchivedClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenArchivedTasksCommand.Execute(null);
    }

    private void ReviewStatusSummaryItemClicked(object? sender, object? statusKey)
    {
        if (sender is null || DataContext is not WorkspaceViewModel viewModel || statusKey is not ReviewExecutionStatus status)
        {
            return;
        }

        ReviewStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenReviewsByStatusCommand.Execute(status);
    }

    private void ReviewStatusActiveClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ReviewStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenActiveReviewsCommand.Execute(null);
    }

    private void ReviewStatusArchivedClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ReviewStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenArchivedReviewsCommand.Execute(null);
    }
}