// -----------------------------------------------------------------------
// <copyright file="WorkspaceStatusBar.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Windows.Input;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceStatusBar : Grid
{
    private double? _activityDistanceFromEnd;

    public WorkspaceStatusBar()
    {
        InitializeComponent();
        ConnectSummary(TaskStatusSummaryButton, browser => browser.OpenActiveTasksCommand,
            browser => browser.OpenArchivedTasksCommand, browser => browser.OpenTasksByStatusCommand);
        ConnectSummary(ReviewStatusSummaryButton, browser => browser.OpenActiveReviewsCommand,
            browser => browser.OpenArchivedReviewsCommand, browser => browser.OpenReviewsByStatusCommand);
    }

    public event EventHandler<RuntimeSettingsSection>? SettingsRequested;

    internal void AttachUsageHost(ScrollViewer host, FlyoutPresenter presenter)
    {
        var flyout = (WorkspaceFlyout)RuntimeUsageButton.Flyout!;
        flyout.Opening += (_, _) => presenter.Content ??= flyout.Content;
        flyout.UseInlineHost(RuntimeUsageButton, host);
        RuntimeUsageButton.Loaded += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            // The window can close before this idle measurement runs.
            if (host.IsVisible || !RuntimeUsageButton.IsLoaded || !RuntimeUsageButton.IsEffectivelyVisible
                || TopLevel.GetTopLevel(RuntimeUsageButton) is not { IsVisible: true, })
            {
                return;
            }

            presenter.Content ??= flyout.EnsureContent(RuntimeUsageButton);
            presenter.Measure(Size.Infinity);
        }, DispatcherPriority.ApplicationIdle);
    }

    internal bool DismissUsage(bool restoreFocus = false)
    {
        if (RuntimeUsageButton.Flyout is not { IsOpen: true, } flyout)
        {
            return false;
        }

        flyout.Hide();
        if (!restoreFocus)
        {
            return true;
        }

        RuntimeUsageButton.Focus();

        return true;
    }

    private void ConnectSummary(Button button, Func<WorkspaceBrowserViewModel, ICommand> active,
        Func<WorkspaceBrowserViewModel, ICommand> archived, Func<WorkspaceBrowserViewModel, ICommand> byStatus)
    {
        var flyout = (WorkspaceFlyout)button.Flyout!;
        flyout.Opening += Connect;

        void Connect(object? sender, EventArgs args)
        {
            flyout.Opening -= Connect;
            var content = (StatusSummaryFlyoutContent)flyout.Content!;
            content.ActiveHeaderClicked += (_, _) => Navigate(active, null);
            content.ArchivedHeaderClicked += (_, _) => Navigate(archived, null);
            content.StatusItemClicked += (_, status) => Navigate(byStatus, status);
        }

        void Navigate(Func<WorkspaceBrowserViewModel, ICommand> select, object? parameter)
        {
            if (DataContext is not WorkspaceViewModel model)
            {
                return;
            }

            var command = select(model.Browser);
            if (!command.CanExecute(parameter))
            {
                return;
            }

            flyout.Hide();
            command.Execute(parameter);
        }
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

    private ScrollViewer AgentActivityScrollViewer
    {
        get
        {
            var popup = (WorkspaceFlyout)AgentActivityButton.Flyout!;
            return ((Control)popup.Content!).GetLogicalDescendants().OfType<ScrollViewer>()
                .Single(item => item.Name == "AgentActivityScrollViewer");
        }
    }

    private void ActivityFlyoutOpening(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        var scroll = AgentActivityScrollViewer;
        scroll.PropertyChanged += ActivityScrollRangeChanged;
        scroll.ScrollChanged += ActivityScrolled;
        viewModel.ActivityFeed.PropertyChanged += ActivitySearchChanged;
        viewModel.OpenActivityPopup();
        scroll.Offset = scroll.ScrollBarMaximum;
    }

    private void ActivitySearchChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(AgentActivityFeedViewModel.ActivitySearchQuery))
        {
            return;
        }

        _activityDistanceFromEnd = null;
        var scroll = AgentActivityScrollViewer;
        scroll.Offset = scroll.ScrollBarMaximum;
    }

    private void ActivityScrolled(object? sender, ScrollChangedEventArgs args)
    {
        if (_activityDistanceFromEnd is not null || args.OffsetDelta.Y >= 0 || args.ExtentDelta.Y != 0
            || sender is not ScrollViewer { Offset.Y: <= 64, } scroll || DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        var distance = scroll.ScrollBarMaximum.Y - scroll.Offset.Y;
        _activityDistanceFromEnd = model.ActivityFeed.LoadEarlierMessages() ? distance : null;
    }

    private void ActivityScrollRangeChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (sender is not ScrollViewer scroll || args.Property != ScrollViewer.ScrollBarMaximumProperty)
        {
            return;
        }

        // Adjust in the layout pass, before painting. Older rows must not move the message being read.
        var previous = args.GetOldValue<Vector>().Y;
        if (_activityDistanceFromEnd is { } distance)
        {
            // Setting Offset can raise the same range change again before Avalonia records its new maximum.
            scroll.Offset = new(0, scroll.ScrollBarMaximum.Y - distance);
            _activityDistanceFromEnd = null;
        }
        else if (Math.Abs(scroll.Offset.Y - previous) <= 1)
        {
            scroll.Offset = scroll.ScrollBarMaximum;
        }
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

        var scroll = AgentActivityScrollViewer;
        scroll.PropertyChanged -= ActivityScrollRangeChanged;
        scroll.ScrollChanged -= ActivityScrolled;
        viewModel.ActivityFeed.PropertyChanged -= ActivitySearchChanged;
        _activityDistanceFromEnd = null;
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
        DismissUsage();
        SettingsRequested?.Invoke(this, RuntimeSettingsSection.Ai);
    }

    private async void PreferProviderClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: RuntimeUsagePopupSection section, } || DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        await model.TogglePreferredProviderAsync(section.Runtime).ConfigureAwait(true);
    }

    private void ReconnectFromUsageFlyout(object? sender, RoutedEventArgs args)
    {
        DismissUsage();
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
        SettingsRequested?.Invoke(this, RuntimeSettingsSection.General);
    }

    private async void UpdateStatusClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await viewModel.ActivateUpdateIndicatorCommand.ExecuteAsync(null).ConfigureAwait(true);
    }
}