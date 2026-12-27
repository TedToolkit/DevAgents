// -----------------------------------------------------------------------
// <copyright file="MainWindow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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

internal sealed partial class MainWindow : SukiWindow
{
    private readonly CancellationTokenSource _monitorCancellation = new();

    private readonly SukiDialogManager _dialogs = new();

    private readonly NavigationStickyHeaders _stickyHeaders;

    private Task? _monitor;

    private bool _initialized;

    private bool _exitRequested;

    private bool _closing;

    private bool _readyToClose;

    private Control? _activeOverlay;

    private ConfirmationDialog? _activeConfirmation;

    private TaskCompletionSource<bool>? _activeConfirmationTcs;

    private (Guid Id, int Revision)? _lastPendingDecision;

    private bool _followChatBottom = true;

    public MainWindow()
    {
        InitializeComponent();
        _stickyHeaders = new(NavigationTree);
        StickyNavigationRows.ItemsSource = _stickyHeaders.Rows;
        NavigationSearchBox.TextChanged += (_, _) => _stickyHeaders.Invalidate();
        NavigationTreeInput.Attach(NavigationTree, ShowNavigationActions);
        DialogHost.Manager = _dialogs;
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachDeferredSurfaceHooks();
        Opened += OnOpened;
        Closing += OnClosing;
    }

    private WorkspaceViewModel? _surfaceHookedModel;

    private void AttachDeferredSurfaceHooks()
    {
        if (ReferenceEquals(_surfaceHookedModel, DataContext))
        {
            return;
        }

        if (_surfaceHookedModel is not null)
        {
            _surfaceHookedModel.PropertyChanged -= OnDeferredSurfaceModelChanged;
            _surfaceHookedModel.Browser.PropertyChanged -= OnDeferredSurfaceBrowserChanged;
        }

        _surfaceHookedModel = DataContext as WorkspaceViewModel;
        if (_surfaceHookedModel is null)
        {
            return;
        }

        _surfaceHookedModel.PropertyChanged += OnDeferredSurfaceModelChanged;
        _surfaceHookedModel.Browser.PropertyChanged += OnDeferredSurfaceBrowserChanged;
        EnsureDeferredSurfaces(_surfaceHookedModel);
    }

    private void OnDeferredSurfaceModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (sender is not WorkspaceViewModel viewModel || args.PropertyName != nameof(WorkspaceViewModel.ShowReviews))
        {
            return;
        }

        EnsureDeferredSurfaces(viewModel);
    }

    private void OnDeferredSurfaceBrowserChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel || args.PropertyName != nameof(WorkspaceBrowserViewModel.ShowWelcome))
        {
            return;
        }

        EnsureDeferredSurfaces(viewModel);
    }

    private void EnsureDeferredSurfaces(WorkspaceViewModel viewModel)
    {
        if (!viewModel.Browser.ShowWelcome && BrowserSurfaceHost.Content is null)
        {
            BrowserSurfaceHost.Content = new WorkspaceBrowserView() { DataContext = viewModel.Browser, };
        }

        if (!viewModel.ShowReviews || ReviewsSurfaceHost.Content is not null)
        {
            return;
        }

        ReviewsSurfaceHost.Content = new ProjectReviewsView() { DataContext = viewModel.Browser, };
    }

    internal Func<bool>? CanHideToTray { get; set; }

    internal event EventHandler? VisibilityStateChanged;

    internal bool IsShownAndUnminimized
    {
        get
        {
            return IsVisible && WindowState != WindowState.Minimized;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty && change.Property != WindowStateProperty)
        {
            return;
        }

        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void RestoreFromTray()
    {
        ShowInTaskbar = true;
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void RequestExplicitExit()
    {
        _exitRequested = true;
        Close();
    }

    internal void OpenSettingsFromTray()
    {
        RestoreFromTray();
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.General);
    }

    internal void OpenPendingDecisionsFromTray()
    {
        RestoreFromTray();
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.ShowChat = true;
        viewModel.ShowPendingDecisions = true;
        if (viewModel.PendingDecisions.Count == 0)
        {
            return;
        }

        var pending = viewModel.PendingDecisions[0].Decision;
        if (!viewModel.OpenPendingDecisionCommand.CanExecute(pending))
        {
            return;
        }

        viewModel.OpenPendingDecisionCommand.Execute(pending);
    }

    internal void ToggleShortcutsOverlay()
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        if (_activeOverlay is RuntimeSettingsView)
        {
            viewModel.CancelShortcutRecording();
            _dialogs.DismissDialog();
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.Shortcuts);
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        if (_initialized || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        _initialized = true;
        EnsureDeferredSurfaces(viewModel);
        _monitor = Task.WhenAll(viewModel.MonitorAsync(_monitorCancellation.Token),
            viewModel.Browser.MonitorAsync(_monitorCancellation.Token), viewModel.MonitorChatAsync(_monitorCancellation.Token));
        viewModel.PropertyChanged += OnChatChanged;
        viewModel.Browser.ConnectionsRequested += OpenConnections;
        viewModel.RestartToUpdateRequested += OnRestartToUpdateRequested;
        viewModel.ExternalUpdateUriRequested += OnExternalUpdateUriRequested;
    }

    private void OnChatChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (sender is not WorkspaceViewModel model)
        {
            return;
        }

        if (args.PropertyName is nameof(WorkspaceViewModel.ChatScope) or nameof(WorkspaceViewModel.DiscussionScope))
        {
            _lastPendingDecision = null;
            _followChatBottom = true;
            model.ShowJumpToLatestChat = false;
            ScrollChatToBottom();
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

    private void ScrollChatToBottom()
    {
        Dispatcher.UIThread.Post(() => ChatPanelScroll.ScrollToEnd(), DispatcherPriority.Background);
    }

    private async void ClearChatClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel { CanClearChat: true, } model)
        {
            return;
        }

        var scope = model.ChatScope;
        var discussion = model.DiscussionScope;
        var request = new ConfirmationRequest(Localization.Chat.ClearConfirmationTitle,
            Localization.Chat.ClearConfirmationMessage(model.ChatScopeTitle), Localization.Chat.Clear,
            Localization.Chat.Cancel, true);
        if (!await ConfirmationDialog.ConfirmAsync(this, request).ConfigureAwait(true)
            || model.ChatScope != scope || model.DiscussionScope != discussion)
        {
            return;
        }

        await model.ClearChatCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private async void OpenPublishedIssue(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatDecisionItem { Decision.Issue.Url: { } url, }, }
            || url.Scheme != Uri.UriSchemeHttps || !string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_readyToClose)
        {
            return;
        }

        if (!_exitRequested
            && args.CloseReason == WindowCloseReason.WindowClosing
            && CanHideToTray?.Invoke() == true)
        {
            args.Cancel = true;
            HideToTray();
            return;
        }

        args.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            Hide();
            await _monitorCancellation.CancelAsync().ConfigureAwait(true);
            if (DataContext is WorkspaceViewModel viewModel)
            {
                viewModel.PrepareForWindowClose();
                if (_initialized)
                {
                    viewModel.PropertyChanged -= OnChatChanged;
                    viewModel.Browser.ConnectionsRequested -= OpenConnections;
                    viewModel.RestartToUpdateRequested -= OnRestartToUpdateRequested;
                    viewModel.ExternalUpdateUriRequested -= OnExternalUpdateUriRequested;
                }

                await viewModel.StopAsync().ConfigureAwait(true);
            }

            if (_monitor is not null)
            {
                await _monitor.ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (_monitorCancellation.IsCancellationRequested)
        {
            // Closing cancels window-owned discovery, monitoring and commands.
        }
        catch (Exception exception) when (WorkspaceViewModel.IsRuntimeCheckFailure(exception))
        {
            Console.Error.WriteLine($"Desktop shutdown failed ({exception.GetType().Name}).");
        }
        finally
        {
            _monitorCancellation.Dispose();
            _readyToClose = true;
            Dispatcher.UIThread.Post(Close);
        }
    }

    private async void OpenFolderClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await WorkspaceWelcomeView.OpenFolderAsync(this, viewModel.Browser).ConfigureAwait(true);
    }

    private void NavigationActionsRequested(object? sender, TappedEventArgs args)
    {
        if (sender is not Control anchor)
        {
            return;
        }

        args.Handled = true;
        ShowNavigationActions(anchor, anchor.DataContext);
    }

    internal void ShowWorkspaceActions(Control anchor, WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        NavigationPopups.ShowWorkspaceActions(anchor, workspace.Path, () => ShowWorkspaceRename(model, workspace),
            () => WorkspaceWelcomeView.RemoveWorkspaceAsync(this, model, workspace));
    }

    private void ShowNavigationActions(Control anchor, object? node)
    {
        if (DataContext is not WorkspaceViewModel model)
        {
            return;
        }

        switch (node)
        {
            case WorkspaceRootNode root:
                ShowWorkspaceActions(anchor, model.Browser, root.Workspace);
                break;

            case WorkspaceProjectEntry project:
                var owner = model.Browser.FindNavigationOwner(project);
                var directory = owner is null ? null : Path.GetFullPath(project.RelativePath, owner.Path);
                NavigationPopups.ShowRepositoryActions(anchor, project.Icon, WorkspaceNavigationBuilder.GetRepositoryUrl(project),
                    directory);
                break;

            case WorkspaceProjectGroup group:
                var groupOwner = model.Browser.FindNavigationOwner(group);
                var groupDirectory = groupOwner is null ? null : WorkspaceNavigationBuilder.GetGroupDirectory(group, groupOwner.Path);
                NavigationPopups.ShowRepositoryActions(anchor, group.Icon, WorkspaceNavigationBuilder.GetGroupUrl(group), groupDirectory);
                break;
        }
    }

    private void WorkspaceBreadcrumbRightTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not Control anchor)
        {
            return;
        }

        args.Handled = true;
        NavigationPopups.ShowBreadcrumbChoices(anchor, model.WorkspaceBreadcrumbChoices);
    }

    private void BreadcrumbRightTapped(object? sender, TappedEventArgs args)
    {
        if (sender is not Control { DataContext: WorkspaceBreadcrumb { Siblings: { } choices, }, } anchor)
        {
            return;
        }

        args.Handled = true;
        NavigationPopups.ShowBreadcrumbChoices(anchor, choices);
    }

    private void NavigationContainerPrepared(object? sender, ContainerPreparedEventArgs args)
    {
        if (args.Container is not TreeViewItem { DataContext: WorkspaceRootNode, } item)
        {
            return;
        }

        item.IsExpanded = true;
    }

    private void OpenSettings(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.General);
    }

    private void UsageFlyoutOpening(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.TryRefreshUsageOnPopupOpen();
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

    private void OpenConnections(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.Connections);
    }

    private async void UpdateStatusClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await viewModel.ActivateUpdateIndicatorCommand.ExecuteAsync(null).ConfigureAwait(true);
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

    private void OnRestartToUpdateRequested(object? sender, EventArgs args)
    {
        RequestExplicitExit();
    }

    private async void OnExternalUpdateUriRequested(object? sender, Uri uri)
    {
        await NavigationLinks.OpenExternalUriAsync(this, uri).ConfigureAwait(true);
    }

    private void TaskStatusSummaryItemClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || sender is not Button { CommandParameter: TaskDisplayStatus status, })
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenTasksByStatus(status);
    }

    private void TaskStatusActiveClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenActiveTasks();
    }

    private void TaskStatusArchivedClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        TaskStatusSummaryButton.Flyout?.Hide();
        viewModel.Browser.OpenArchivedTasks();
    }

    private void ShowSettings(WorkspaceViewModel viewModel, RuntimeSettingsSection section)
    {
        if (_activeOverlay is RuntimeSettingsView existingSettings)
        {
            existingSettings.SelectSection(section);
            return;
        }

        var settings = new RuntimeSettingsView() { DataContext = viewModel, };
        settings.SelectSection(section);
        settings.CloseRequested += (_, _) => _dialogs.DismissDialog();
        if (!ShowOverlay(settings))
        {
            return;
        }

        viewModel.RefreshEngineeringToolsCommand.Execute(null);
    }

    internal void ShowWorkspaceRename(WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        var rename = new WorkspaceRenameDialog(workspace.Name);
        rename.CloseRequested += (_, _) => _dialogs.DismissDialog();
        rename.RenameRequested += async (_, name) =>
        {
            _dialogs.DismissDialog();
            await model.RenameWorkspaceAsync(workspace, name).ConfigureAwait(true);
        };
        ShowOverlay(rename);
    }

    internal Task<bool> ShowConfirmationAsync(ConfirmationRequest request)
    {
        if (_activeConfirmationTcs is not null)
        {
            DismissConfirmation(false);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new ConfirmationDialog()
        {
            DataContext = request,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _activeConfirmation = dialog;
        _activeConfirmationTcs = tcs;
        dialog.Completed += (_, result) => DismissConfirmation(result);

        ConfirmationOverlayHost.Children.Clear();
        ConfirmationOverlayHost.Children.Add(dialog);
        ConfirmationOverlayHost.IsVisible = true;
        return tcs.Task;
    }

    private void DismissConfirmation(bool result)
    {
        ConfirmationOverlayHost.Children.Clear();
        ConfirmationOverlayHost.IsVisible = false;
        _activeConfirmation = null;
        var tcs = _activeConfirmationTcs;
        _activeConfirmationTcs = null;
        tcs?.TrySetResult(result);
    }

    private void ConfirmationBackdropPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!ReferenceEquals(args.Source, ConfirmationOverlayHost))
        {
            return;
        }

        DismissConfirmation(false);
        args.Handled = true;
    }

    private bool ShowOverlay(Control content)
    {
        if (!_dialogs.CreateDialog().WithContent(content).ShowCardBackground(false).Dismiss().ByClickingBackground().TryShow())
        {
            return false;
        }

        _activeOverlay = content;
        content.DetachedFromVisualTree += OnOverlayDetached;
        return true;
    }

    private void OnOverlayDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (sender is not Control control)
        {
            return;
        }

        control.DetachedFromVisualTree -= OnOverlayDetached;
        if (control is RuntimeSettingsView && DataContext is WorkspaceViewModel viewModel)
        {
            viewModel.CancelShortcutRecording();
        }

        if (!ReferenceEquals(_activeOverlay, control))
        {
            return;
        }

        _activeOverlay = null;
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        if (viewModel.IsRecordingShortcut)
        {
            await RuntimeSettingsView.HandleShortcutRecordingKeyDownAsync(args, viewModel).ConfigureAwait(true);
            return;
        }

        var isTextInput = DesktopShortcuts.IsTextInput(args.Source);
        var isChatPromptInput = args.Source is Control sourceControl
            && (ReferenceEquals(sourceControl, ChatPromptBox)
                || (sourceControl.FindAncestorOfType<TextBox>() is { } box && ReferenceEquals(box, ChatPromptBox)));

        var actions = new DesktopShortcutActions(
            NavigateBack: () =>
            {
                if (!viewModel.Browser.CanNavigateBack)
                {
                    return;
                }

                viewModel.Browser.NavigateBackCommand.Execute(null);
            },
            NavigateForward: () =>
            {
                if (!viewModel.Browser.CanNavigateForward)
                {
                    return;
                }

                viewModel.Browser.NavigateForwardCommand.Execute(null);
            },
            SearchNavigation: () =>
            {
                viewModel.ShowNavigation = true;
                NavigationSearchBox.Focus();
                NavigationSearchBox.SelectAll();
            },
            RefreshScope: () =>
            {
                if (!viewModel.Browser.RefreshCommand.CanExecute(null))
                {
                    return;
                }

                viewModel.Browser.RefreshCommand.Execute(null);
            },
            ToggleNavigation: () => viewModel.ToggleNavigationCommand.Execute(null),
            ToggleChat: () => viewModel.ToggleChatCommand.Execute(null),
            SendChat: () =>
            {
                if (!viewModel.SendChatCommand.CanExecute(null))
                {
                    return;
                }

                viewModel.SendChatCommand.Execute(null);
            },
            OpenSettings: () => ShowSettings(viewModel, RuntimeSettingsSection.General),
            ToggleShortcuts: ToggleShortcutsOverlay,
            CloseWindow: Close,
            ExitApplication: RequestExplicitExit,
            DismissOverlayOrDetail: () =>
            {
                if (_activeConfirmation is not null)
                {
                    DismissConfirmation(false);
                    return true;
                }

                if (_activeOverlay is not null)
                {
                    _dialogs.DismissDialog();
                    return true;
                }

                if (isTextInput || !viewModel.Browser.IsIssueDetailOpen
                    || !viewModel.Browser.CloseIssueDetailCommand.CanExecute(null))
                {
                    return false;
                }

                viewModel.Browser.CloseIssueDetailCommand.Execute(null);
                return true;
            });

        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None
            && _activeConfirmation is null && isTextInput)
        {
            if (args.Source is Control textSource
                && textSource.FindAncestorOfType<MarkdownEditableField>() is { } markdownField)
            {
                markdownField.ExitEditing();
            }

            FocusManager?.Focus(null);
            args.Handled = true;
            return;
        }

        DesktopShortcuts.HandleKeyDown(args, isTextInput, isChatPromptInput, viewModel.ShortcutOverrides, actions);
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        var point = args.GetCurrentPoint(this);
        if (point.Properties.IsXButton1Pressed && viewModel.Browser.CanNavigateBack)
        {
            viewModel.Browser.NavigateBackCommand.Execute(null);
            args.Handled = true;
        }
        else if (point.Properties.IsXButton2Pressed && viewModel.Browser.CanNavigateForward)
        {
            viewModel.Browser.NavigateForwardCommand.Execute(null);
            args.Handled = true;
        }
    }

    private void NavigationTreeTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || !viewModel.ShowReviews
            || args.Source is not Control control
            || control.FindAncestorOfType<ToggleButton>() is not null
            || control.FindAncestorOfType<TreeViewItem>() is null)
        {
            return;
        }

        viewModel.OpenTasksCommand.Execute(null);
    }

    private async void StickyNavigationClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel model || sender is not Button { DataContext: StickyNavigationHeader header, })
        {
            return;
        }

        model.OpenTasksCommand.Execute(null);
        await model.Browser.NavigateTreeItemAsync(header.Node).ConfigureAwait(true);
    }

    private void StickyNavigationWheelChanged(object? sender, PointerWheelEventArgs args)
    {
        _stickyHeaders.Scroll(args.Delta);
        args.Handled = true;
    }

    private void WorkspaceSurfaceSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.SetWorkspaceSurfaceWidth(args.NewSize.Width);
    }

    private void PaneSplitterDragStarted(object? sender, VectorEventArgs args)
    {
        (sender as Thumb)?.FindAncestorOfType<SplitView>()?.Classes.Add("resizing");
    }

    private void PaneSplitterDragDelta(object? sender, VectorEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || (sender as Thumb)?.FindAncestorOfType<SplitView>() is not { } pane)
        {
            return;
        }

        if (pane.PanePlacement == SplitViewPanePlacement.Right)
        {
            viewModel.ResizeChat(-args.Vector.X);
        }
        else
        {
            viewModel.ResizeNavigation(args.Vector.X);
        }
    }

    private void PaneSplitterDragCompleted(object? sender, VectorEventArgs args)
    {
        (sender as Thumb)?.FindAncestorOfType<SplitView>()?.Classes.Remove("resizing");
    }
}