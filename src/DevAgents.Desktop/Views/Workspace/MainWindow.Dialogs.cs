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
using SukiUI.Dialogs;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    internal Control? ActiveOverlay
    {
        get
        {
            return _activeOverlay;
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
        if (IsChatFocused || _activeOverlay is not null)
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
            _activeOverlay = dialog;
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
            _activeOverlay = null;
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
        if (_activeOverlay is RuntimeSettingsView existingSettings)
        {
            existingSettings.SelectSection(section);
            return;
        }

        var settings = new RuntimeSettingsView() { DataContext = viewModel, };
        settings.SelectSection(section);
        settings.CloseRequested += (_, _) => _dialogs.DismissDialog();
        ShowOverlay(settings);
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
        if (IsChatFocused
            || !_dialogs.CreateDialog().WithContent(content).ShowCardBackground(false).Dismiss().ByClickingBackground().TryShow())
        {
            return false;
        }

        _activeOverlay = content;
        content.DetachedFromVisualTree += OnOverlayDetached;
        return true;
    }

    private void OnDialogDismissed(object? sender, SukiDialogManagerEventArgs args)
    {
        ClearActiveOverlay(args.Dialog.Content as Control ?? _activeOverlay);
    }

    private void OnOverlayDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        ClearActiveOverlay(sender as Control);
    }

    private void ClearActiveOverlay(Control? control)
    {
        if (control is null)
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
}