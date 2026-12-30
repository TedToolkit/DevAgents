// -----------------------------------------------------------------------
// <copyright file="MainWindow.Chat.cs" company="TedToolkit">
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
    private async void CopyOwnerMessageClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: ChatMessageItem { IsOwner: true, } message, } button || Clipboard is not { } clipboard)
        {
            return;
        }

        args.Handled = true;
        try
        {
            await clipboard.SetTextAsync(message.Text).ConfigureAwait(true);
            if (button.Content is Material.Icons.Avalonia.MaterialIcon icon)
            {
                icon.Kind = Material.Icons.MaterialIconKind.Check;
                await Task.Delay(1200).ConfigureAwait(true);
                icon.Kind = Material.Icons.MaterialIconKind.ContentCopy;
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException
            or System.Runtime.InteropServices.COMException)
        {
            ToolTip.SetTip(button, exception.Message);
        }
    }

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
}