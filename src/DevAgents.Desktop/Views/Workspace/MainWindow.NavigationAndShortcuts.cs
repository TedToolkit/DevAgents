// -----------------------------------------------------------------------
// <copyright file="MainWindow.NavigationAndShortcuts.cs" company="TedToolkit">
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

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    private WorkspaceProjectEntry? _projectBeforeTreePress;

    internal void ToggleShortcutsOverlay()
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        if (ActiveOverlay is RuntimeSettingsView)
        {
            viewModel.CancelShortcutRecording();
            DialogHost.Dismiss();
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.Shortcuts);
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

    private async void OnWindowKeyDown(object? sender, KeyEventArgs args)
    {
        if (ChatTransitionLayer.IsVisible)
        {
            FinishChatTransition();
        }

        if (args.Key == Key.Escape && StatusBar.DismissUsage(restoreFocus: true))
        {
            args.Handled = true;
            return;
        }

        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        if (args.Key == Key.Escape && args.Source is IssueAnnotationHighlightLayer highlights && highlights.CancelResize())
        {
            args.Handled = true;
            return;
        }

        if (ChatImageViewer.IsVisible && !DesktopShortcuts.IsTextInput(args.Source)
            && ConfirmationOverlayHost.Active is null && PopupCoordinator.Active is null
            && args.KeyModifiers == KeyModifiers.None && args.Key is Key.Left or Key.Right)
        {
            MoveChatImage(args.Key == Key.Left ? -1 : 1);
            args.Handled = true;
            return;
        }

        if (IsChatFocused && ConfirmationOverlayHost.Active is null && args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None)
        {
            if (PopupCoordinator.Active is not null)
            {
                PopupCoordinator.CloseActive();
            }
            else if (_regionEdit is not null)
            {
                ResetRegionDrag();
                LayoutChatRegions();
            }
            else if (ChatDrawingLayer.IsVisible || _selectedChatNote is not null)
            {
                FinishChatAnnotation(sender, args);
            }
            else
            {
                CollapseChatView();
            }

            args.Handled = true;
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

        // Handle Enter before the multiline TextBox consumes it. Shift+Enter stays with the editor.
        if (isChatPromptInput && args.Key == Key.Enter && args.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
        {
            if (args.KeyModifiers == KeyModifiers.None)
            {
                args.Handled = true;
                SendChat();
            }

            return;
        }

        void SendChat()
        {
            if (!viewModel.CanSendChat || !viewModel.SendChatCommand.CanExecute(null))
            {
                return;
            }

            viewModel.SendChatCommand.Execute(null);
        }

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
            SendChat: SendChat,
            OpenSettings: () => ShowSettings(viewModel, RuntimeSettingsSection.General),
            ToggleShortcuts: ToggleShortcutsOverlay,
            CloseWindow: Close,
            ExitApplication: RequestExplicitExit,
            DismissOverlayOrDetail: () =>
            {
                if (ConfirmationOverlayHost.Active is not null)
                {
                    ConfirmationOverlayHost.Dismiss();
                    return true;
                }

                if (ActiveOverlay is not null)
                {
                    DialogHost.Dismiss();
                    return true;
                }

                if (isTextInput || !viewModel.Browser.IsIssueDetailOpen
                    || !viewModel.Browser.CloseIssueDetailCommand.CanExecute(null))
                {
                    return false;
                }

                viewModel.Browser.CloseIssueDetailCommand.Execute(null);
                return true;
            },
            CaptureDiagnosticSnapshot: OpenDiagnosticsFlyout);

        if (args.Key == Key.Escape && args.KeyModifiers == KeyModifiers.None
            && ConfirmationOverlayHost.Active is null && isTextInput)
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

        DesktopShortcuts.HandleKeyDown(args, isTextInput, isChatPromptInput, viewModel.ShortcutOverrides, actions, IsChatFocused);
    }

    private void OnWindowPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (ChatTransitionLayer.IsVisible)
        {
            FinishChatTransition();
        }

        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        if (IsChatFocused)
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

    private async void NavigationTreeTapped(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel || args.Source is not Control control
            || control.FindAncestorOfType<ToggleButton>() is not null
            || (control as TreeViewItem ?? control.FindAncestorOfType<TreeViewItem>()) is not { } row)
        {
            return;
        }

        if (viewModel.ShowReviews)
        {
            viewModel.OpenTasksCommand.Execute(null);
        }

        // A second click on the selected project does not raise SelectionChanged.
        var browser = viewModel.Browser;
        if (row.DataContext is not WorkspaceProjectEntry entry || !ReferenceEquals(entry, _projectBeforeTreePress)
            || !ReferenceEquals(entry, browser.SelectedEntry) || browser.ActiveWorkspaceNode is not { } root)
        {
            return;
        }

        await browser.NavigateBreadcrumbAsync(root, entry, ProjectTabIndex.ISSUES).ConfigureAwait(true);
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
}