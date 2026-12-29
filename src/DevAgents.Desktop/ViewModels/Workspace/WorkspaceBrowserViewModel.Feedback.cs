// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Feedback.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQueuedFeedback))]
    public partial IReadOnlyList<DeliveryFeedbackEditor> FeedbackEditors { get; set; } = [];

    public bool HasQueuedFeedback
    {
        get
        {
            return FeedbackEditors.Count > 0;
        }
    }

    [ObservableProperty]
    public partial string TrialInstructions { get; set; } = "";

    [ObservableProperty]
    public partial string PreviousFeedback { get; set; } = "";

    private void BindTrial(PreparedTask? task)
    {
        var delivery = task?.Delivery;
        if (task is null || delivery?.ApprovalRequestId is not { } request
            || delivery.DeliveryPhase != TaskDeliveryPhases.AWAITING_APPROVAL)
        {
            FeedbackEditors = [];
            TrialInstructions = "";
            PreviousFeedback = "";
            return;
        }

        var criteria = task.Current.AcceptanceCriteria.Select(item => item.Proof == item.Outcome || string.IsNullOrWhiteSpace(item.Proof)
            ? item.Outcome
            : $"{item.Outcome} — {item.Proof}");
        TrialInstructions = string.Join("\n", criteria.DefaultIfEmpty(task.Current.Objective).Select(text => $"• {text}"));
        PreviousFeedback = ChatImagePacket.DisplayText(task.WorkflowRevisions
            ?.LastOrDefault(item => item.DefinitionRevision == task.Current.Revision)
            ?.Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Review)
            ?.Attempts.LastOrDefault(attempt => attempt.Actor == TaskWorkflowActor.Human
                && attempt.State == TaskWorkflowAttemptState.ChangesRequested)?.Summary ?? "");

        // Preserve unsaved edits while unrelated Task updates or new feedback arrive.
        var editors = delivery.QueuedNotes.Select(note => FeedbackEditors.FirstOrDefault(
            item => item.Request == request && item.Original == note) ?? new(request, note)).ToArray();
        if (FeedbackEditors.SequenceEqual(editors))
        {
            return;
        }

        FeedbackEditors = editors;
    }

    [RelayCommand]
    private Task SaveFeedbackAsync(DeliveryFeedbackEditor note)
    {
        return UpdateFeedbackAsync(note, note.Text);
    }

    [RelayCommand]
    private Task RemoveFeedbackAsync(DeliveryFeedbackEditor note)
    {
        return UpdateFeedbackAsync(note, null);
    }

    private async Task UpdateFeedbackAsync(DeliveryFeedbackEditor note, string? replacement)
    {
        if (!AwaitingDeliveryApproval || IsSubmittingWorkflowNeedsInput || _taskService is null
            || SelectedTask is not { Task.Delivery.ApprovalRequestId: { } request, } selected
            || request != note.Request || SelectionKey(selected) is not { } key || !IsTaskScopeOperational())
        {
            return;
        }

        if (replacement is not null && string.IsNullOrWhiteSpace(replacement))
        {
            DecisionError = Localization.ProjectSettings.DeliveryFeedback;
            return;
        }

        IsSubmittingWorkflowNeedsInput = true;
        DecisionError = "";
        try
        {
            await _taskService.EditDeliveryFeedbackAsync(key.Root, key.ProjectStateId, key.Project, key.TaskId,
                request, note.Original, replacement, CancellationToken.None).ConfigureAwait(true);
            await RefreshTaskDataAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException or NotSupportedException)
        {
            DecisionError = ex.Message;
        }
        finally
        {
            IsSubmittingWorkflowNeedsInput = false;
        }
    }
}