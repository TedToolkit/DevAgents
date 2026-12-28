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
    public partial bool IsDictatingPrompt { get; private set; }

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
    private async Task StartDictationAsync()
    {
        if (!CanTypeChatInput || IsDictating)
        {
            return;
        }

        IsDictatingPrompt = true;
        try
        {
            await RecordSpeechAsync(text => Prompt = AppendSpeech(Prompt, text), message => ChatDiagnostic = message).ConfigureAwait(true);
        }
        finally
        {
            IsDictatingPrompt = false;
        }
    }

    internal async Task DictateFieldAsync(object target, Action<string> append, Action<string> report)
    {
        if (IsDictating)
        {
            return;
        }

        var scope = ChatScope;
        var issue = Browser.DetailIssue?.Id;
        var workflow = ReferenceEquals(target, Browser) && Browser.IsTaskDetailOpen;
        var task = Browser.SelectedTask is { } selected ? Browser.SelectionKey(selected) : null;

        bool CanEditTarget()
        {
            if (target is ChatImageAnnotation note)
            {
                return CanTypeChatInput && ChatImages.Any(image => image.Annotations.Contains(note));
            }

            if (workflow)
            {
                return task is not null && Browser.IsTaskDetailOpen && Browser.CanRespondToWorkflowNeedsInput
                    && !Browser.IsSubmittingWorkflowNeedsInput && Browser.SelectedTask is { } current
                    && Browser.SelectionKey(current) == task;
            }

            if (target is TaskDefinitionEditor or TaskBulletEditor or TaskCriterionEditor)
            {
                return CanEditTaskField(target);
            }

            return Browser.IsIssueDetailOpen && Browser.CanEditIssueAnnotations && ChatScope == scope && Browser.DetailIssue?.Id == issue
                && (target is IssueAnnotationCommentViewModel comment
                    ? Browser.IssueAnnotationComments.Contains(comment)
                    : ReferenceEquals(target, Browser) && Browser.HasGeneralIssueAnnotation);
        }

        if (!CanEditTarget())
        {
            return;
        }

        Browser.IsDictatingWorkflowInput = workflow;
        try
        {
            await RecordSpeechAsync(text =>
            {
                // Speech recognition may complete after navigation, removal or a permission change.
                if (!CanEditTarget())
                {
                    return;
                }

                append(text);
            }, report).ConfigureAwait(true);
        }
        finally
        {
            Browser.IsDictatingWorkflowInput = false;
        }
    }

    private bool CanEditTaskField(object target)
    {
        if (!Browser.IsTaskDetailOpen || !Browser.CanEditTaskDefinition || Browser.DefinitionEditor is not { } editor)
        {
            return false;
        }

        return target switch
        {
            TaskBulletEditor bullet => editor.Scope.Contains(bullet) || editor.Constraints.Contains(bullet),
            TaskCriterionEditor criterion => editor.Criteria.Contains(criterion),
            _ => ReferenceEquals(target, editor),
        };
    }

    internal static string AppendSpeech(string original, string text)
    {
        var separator = original.Length == 0 || char.IsWhiteSpace(original[^1]) ? "" : " ";
        return original + separator + text.Trim();
    }

    private async Task RecordSpeechAsync(Action<string> append, Action<string> report)
    {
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
        report("");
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
                report(Localization.Chat.NoSpeech);
                return;
            }

            append(result);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The conversation changed or the window closed.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (!cancellation.IsCancellationRequested)
            {
                report(Localization.Chat.DictationFailed);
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