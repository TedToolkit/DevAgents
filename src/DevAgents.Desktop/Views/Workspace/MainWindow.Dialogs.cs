// -----------------------------------------------------------------------
// <copyright file="MainWindow.Dialogs.cs" company="TedToolkit">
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
    internal Control? ActiveOverlay
    {
        get
        {
            return DialogHost.Active ?? ChatReaderHost.Child;
        }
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

    private void ExpandChatMessageClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatMessageItem item, })
        {
            return;
        }

        Func<Task>? onSubmitQuestions = DataContext is WorkspaceViewModel viewModel
            ? () => viewModel.SubmitChatQuestionsCommand.ExecuteAsync(null)
            : null;
        var dialog = new ChatMessageReaderDialog(item, onSubmitQuestions);
        ShowChatReader(dialog, (Button)sender);
    }

    private void ExpandChatDecisionClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatDecisionItem item, }
            || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        var decision = item.Decision;
        var dialog = new ChatMessageReaderDialog(
            item,
            onApprove: () => viewModel.ApproveDecisionCommand.ExecuteAsync(decision),
            onReject: () => viewModel.RejectDecisionCommand.ExecuteAsync(decision),
            onRevise: () => viewModel.ReviseDecisionCommand.Execute(decision),
            isBusy: viewModel.IsChatBusy);
        ShowChatReader(dialog, (Button)sender);
    }

    private Func<Control?>? _readerOrigin;

    private Border? FindReaderCard(object? source)
    {
        return ChatPanelScroll.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(card => card.Classes.Contains("chatAgentCard") && (source, card.DataContext) switch
            {
                (ChatMessageItem before, ChatMessageItem after) => before.Message.Id == after.Message.Id,
                (ChatDecisionItem before, ChatDecisionItem after) => before.Decision.Id == after.Decision.Id,
                _ => false,
            });
    }

    internal void ShowChatReader(ChatMessageReaderDialog dialog, Button? trigger = null)
    {
        if (IsChatFocused || ActiveOverlay is not null)
        {
            return;
        }

        if (DataContext is WorkspaceViewModel { IsDictating: true, } model)
        {
            model.StopDictationCommand.Execute(null);
        }

        var source = trigger?.DataContext;
        _readerOrigin = () => FindReaderCard(source);
        ChangeChatView(ChatReaderHost, _readerOrigin, true, () =>
        {
            ChatReaderTitleHost.Child = dialog.TitleBar;
            dialog.CloseRequested += CloseChatReader;
            ChatReaderHost.Child = dialog;
            ChatReaderHost.IsVisible = true;
        });
        dialog.FindControl<Button>("CopyButton")?.Focus();
    }

    private void CloseChatReader(object? sender, EventArgs args)
    {
        if (ChatReaderHost.Child is not ChatMessageReaderDialog dialog)
        {
            return;
        }

        ChangeChatView(ChatReaderHost, _readerOrigin!, false, () =>
        {
            dialog.CloseRequested -= CloseChatReader;
            ChatReaderTitleHost.Child = null;
            ChatReaderHost.Child = null;
            ChatReaderHost.IsVisible = false;
            _readerOrigin = null;
        });
        ChatPromptBox.Focus();
    }

    private async void OpenFolderClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        await WorkspaceWelcomeView.OpenFolderAsync(this, viewModel.Browser).ConfigureAwait(true);
    }

    internal void ShowWorkspaceActions(Control anchor, WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        NavigationPopups.ShowWorkspaceActions(anchor, workspace.Path, () => ShowWorkspaceRename(model, workspace),
            () => WorkspaceWelcomeView.RemoveWorkspaceAsync(this, model, workspace));
    }

    private void OpenSettings(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.General);
    }

    private void OpenConnections(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.Connections);
    }

    private void ShowSettings(WorkspaceViewModel viewModel, RuntimeSettingsSection section)
    {
        if (ActiveOverlay is RuntimeSettingsView existingSettings)
        {
            existingSettings.SelectSection(section);
            return;
        }

        if (IsChatFocused || ActiveOverlay is not null)
        {
            return;
        }

        var settings = new RuntimeSettingsView() { DataContext = viewModel, };
        settings.SelectSection(section);
        settings.CloseRequested += (_, _) => DialogHost.Dismiss();
        DialogHost.Show(settings);
    }

    internal void ShowWorkspaceRename(WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        var rename = new WorkspaceRenameDialog(workspace.Name);
        rename.CloseRequested += (_, _) => DialogHost.Dismiss();
        rename.RenameRequested += async (_, name) =>
        {
            DialogHost.Dismiss();
            await model.RenameWorkspaceAsync(workspace, name).ConfigureAwait(true);
        };
        if (IsChatFocused || ActiveOverlay is not null)
        {
            return;
        }

        DialogHost.Show(rename);
    }

    internal Task<bool> ShowConfirmationAsync(ConfirmationRequest request)
    {
        return ConfirmationDialog.ShowAsync(ConfirmationOverlayHost, request);
    }
}