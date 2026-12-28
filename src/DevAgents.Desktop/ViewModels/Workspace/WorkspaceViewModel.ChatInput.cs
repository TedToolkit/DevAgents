// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly IChatDictationService? _dictation;

    private readonly Dictionary<ChatConversationKey, (ChatImage Image, Bitmap Preview)> _chatImages = [];

    private TaskCompletionSource? _stopDictation;

    private Action? _cancelDictation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    public partial bool IsDictating { get; private set; }

    public Bitmap? ChatImagePreview
    {
        get
        {
            return _chatImages.GetValueOrDefault(CurrentConversationKey).Preview;
        }
    }

    public bool HasChatImage
    {
        get
        {
            return ChatImagePreview is not null;
        }
    }

    internal void AttachChatImage(ChatImage image, Bitmap preview)
    {
        RemoveChatImage();
        _chatImages[CurrentConversationKey] = (image, preview);
        RefreshChatImage();
    }

    [RelayCommand]
    private void RemoveChatImage()
    {
        ClearChatImage(CurrentConversationKey);
    }

    private void ClearChatImage(in ChatConversationKey key)
    {
        if (!_chatImages.Remove(key, out var removed))
        {
            return;
        }

        RefreshChatImage();
        removed.Preview.Dispose();
    }

    private void RefreshChatImage()
    {
        OnPropertyChanged(nameof(ChatImagePreview));
        OnPropertyChanged(nameof(HasChatImage));
    }

    [RelayCommand]
    private void StopDictation()
    {
        _stopDictation?.TrySetResult();
    }

    private void CancelDictation()
    {
        _cancelDictation?.Invoke();
    }

    [RelayCommand]
    private async Task StartDictationAsync()
    {
        if (!CanTypeChatInput || IsDictating)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _cancelDictation = cancellation.Cancel;
        _stopDictation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IsDictating = true;
        ChatDiagnostic = "";
        try
        {
            if (_dictation is null)
            {
                throw new PlatformNotSupportedException();
            }

            var result = await _dictation.DictateAsync(_stopDictation.Task, cancellation.Token).ConfigureAwait(true);
            cancellation.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(result))
            {
                ChatDiagnostic = Localization.Chat.NoSpeech;
                return;
            }

            var separator = Prompt.Length == 0 || char.IsWhiteSpace(Prompt[^1]) ? "" : " ";
            Prompt += separator + result.Trim();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The conversation changed or the window closed.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                ChatDiagnostic = Localization.Chat.DictationFailed;
            }
        }
        finally
        {
            IsDictating = false;
            _stopDictation = null;
            _cancelDictation = null;
        }
    }
}