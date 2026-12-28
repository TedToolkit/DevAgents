// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.ChatInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;

using Avalonia.Media.Imaging;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly IChatDictationService? _dictation;

    private readonly Dictionary<ChatConversationKey, ObservableCollection<ChatImageItem>> _chatImages = [];

    private TaskCompletionSource? _stopDictation;

    private Action? _cancelDictation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    public partial bool IsDictating { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSendChat))]
    public partial bool IsAddingChatImages { get; internal set; }

    [ObservableProperty]
    public partial string DictationTime { get; private set; } = "00:00";

    [ObservableProperty]
    public partial IReadOnlyList<double> DictationLevels { get; private set; } = [];

    public IReadOnlyList<ChatImageItem> ChatImages
    {
        get
        {
            return _chatImages.TryGetValue(CurrentConversationKey, out var items) ? items : [];
        }
    }

    public bool HasChatImage
    {
        get
        {
            return ChatImages.Count != 0;
        }
    }

    internal void AttachChatImage(ChatImage image, Bitmap preview)
    {
        var key = CurrentConversationKey;
        if (!_chatImages.TryGetValue(key, out var items))
        {
            items = [];
            _chatImages.Add(key, items);
        }

        var item = new ChatImageItem(image, preview);
        item.Annotations.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CanSendChat));
        items.Add(item);
        RefreshChatImages();
    }

    [RelayCommand]
    private void RemoveChatImage(ChatImageItem? item)
    {
        var key = CurrentConversationKey;
        if (item is null || IsSendingChat || !_chatImages.TryGetValue(key, out var items) || !items.Remove(item))
        {
            return;
        }

        if (items.Count == 0)
        {
            _chatImages.Remove(key);
        }

        RefreshChatImages();
        item.Preview.Dispose();
    }

    private void ClearChatImages(in ChatConversationKey key)
    {
        if (!_chatImages.Remove(key, out var removed))
        {
            return;
        }

        RefreshChatImages();
        foreach (var item in removed)
        {
            item.Preview.Dispose();
        }
    }

    private void RefreshChatImages()
    {
        OnPropertyChanged(nameof(ChatImages));
        OnPropertyChanged(nameof(HasChatImage));
        OnPropertyChanged(nameof(CanSendChat));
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
    private async Task StartDictationAsync(ChatImageAnnotation? note)
    {
        if (!CanTypeChatInput || IsDictating)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _cancelDictation = cancellation.Cancel;
        _stopDictation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = Stopwatch.StartNew();
        var peak = 0;
        var levels = new Progress<int>(level => peak = Math.Max(peak, Math.Clamp(level, 0, 100)));
        DictationLevels = Enumerable.Repeat(3d, 12).ToArray();
        DictationTime = "00:00";
        var timer = new DispatcherTimer() { Interval = TimeSpan.FromMilliseconds(100), };
        timer.Tick += (_, _) =>
        {
            DictationTime = started.Elapsed.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
            DictationLevels = [.. DictationLevels.Skip(1), 3 + (17 * Math.Sqrt(peak / 100d)),];
            peak = 0;
        };
        timer.Start();
        IsDictating = true;
        ChatDiagnostic = "";
        try
        {
            if (_dictation is null)
            {
                throw new PlatformNotSupportedException();
            }

            var result = await _dictation.DictateAsync(_stopDictation.Task, levels, cancellation.Token).ConfigureAwait(true);
            cancellation.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(result))
            {
                ChatDiagnostic = Localization.Chat.NoSpeech;
                return;
            }

            var original = note?.Text ?? Prompt;
            var separator = original.Length == 0 || char.IsWhiteSpace(original[^1]) ? "" : " ";
            var transcript = original + separator + result.Trim();
            if (note is null)
            {
                Prompt = transcript;
            }
            else
            {
                note.Text = transcript;
            }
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
            timer.Stop();
            IsDictating = false;
            _stopDictation = null;
            _cancelDictation = null;
        }
    }
}