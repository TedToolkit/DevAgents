// -----------------------------------------------------------------------
// <copyright file="ReviewStatusPresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal static class ReviewStatusPresentation
{
    public static bool IsArchived(ReviewExecutionStatus status)
    {
        return status is ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled;
    }

    public static bool IsActiveHighlight(ReviewExecutionStatus status)
    {
        return status is ReviewExecutionStatus.Running
            or ReviewExecutionStatus.Queued
            or ReviewExecutionStatus.ReadyForTriage
            or ReviewExecutionStatus.Publishing
            or ReviewExecutionStatus.Paused
            or ReviewExecutionStatus.Failed;
    }

    public static string Text(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Idle => Localization.Reviews.StatusIdle,
            ReviewExecutionStatus.Queued => Localization.Reviews.StatusQueued,
            ReviewExecutionStatus.Running => Localization.Reviews.StatusRunning,
            ReviewExecutionStatus.Paused => Localization.Reviews.StatusPaused,
            ReviewExecutionStatus.ReadyForTriage => Localization.Reviews.StatusReadyForTriage,
            ReviewExecutionStatus.Publishing => Localization.Reviews.StatusPublishing,
            ReviewExecutionStatus.Published => Localization.Reviews.StatusPublished,
            ReviewExecutionStatus.Failed => Localization.Reviews.StatusFailed,
            ReviewExecutionStatus.Cancelled => Localization.Reviews.StatusCancelled,
            _ => Localization.Reviews.StatusIdle,
        };
    }

    public static string Description(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Idle => Localization.Reviews.StatusIdleDescription,
            ReviewExecutionStatus.Queued => Localization.Reviews.StatusQueuedDescription,
            ReviewExecutionStatus.Running => Localization.Reviews.StatusRunningDescription,
            ReviewExecutionStatus.Paused => Localization.Reviews.StatusPausedDescription,
            ReviewExecutionStatus.ReadyForTriage => Localization.Reviews.StatusReadyForTriageDescription,
            ReviewExecutionStatus.Publishing => Localization.Reviews.StatusPublishingDescription,
            ReviewExecutionStatus.Published => Localization.Reviews.StatusPublishedDescription,
            ReviewExecutionStatus.Failed => Localization.Reviews.StatusFailedDescription,
            ReviewExecutionStatus.Cancelled => Localization.Reviews.StatusCancelledDescription,
            _ => "",
        };
    }

    public static string ActionsHint(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Idle =>
                $"{Localization.Reviews.Start} → {Localization.Reviews.StatusQueued} / {Localization.Reviews.StatusRunning}",
            ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running =>
                $"{Localization.Reviews.Pause} → {Localization.Reviews.StatusPaused}"
                + $"  ·  {Localization.Reviews.CancelReview} → {Localization.Reviews.StatusCancelled}",
            ReviewExecutionStatus.Paused =>
                $"{Localization.Reviews.Resume} → {Localization.Reviews.StatusQueued}"
                + $"  ·  {Localization.Reviews.CancelReview} → {Localization.Reviews.StatusCancelled}",
            ReviewExecutionStatus.ReadyForTriage =>
                $"{Localization.Reviews.ReReview} → {Localization.Reviews.StatusQueued}"
                + $"  ·  {Localization.Reviews.PublishReview} → {Localization.Reviews.StatusPublished}"
                + $"  ·  {Localization.Reviews.CancelReview} → {Localization.Reviews.StatusCancelled}",
            ReviewExecutionStatus.Failed =>
                $"{Localization.Reviews.Retry} → {Localization.Reviews.StatusQueued}"
                + $"  ·  {Localization.Reviews.CancelReview} → {Localization.Reviews.StatusCancelled}",
            ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled =>
                $"{Localization.Reviews.ReReview} → {Localization.Reviews.StatusQueued}",
            _ => "",
        };
    }

    public static MaterialIconKind Icon(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Idle => MaterialIconKind.CircleOutline,
            ReviewExecutionStatus.Queued => MaterialIconKind.ClockOutline,
            ReviewExecutionStatus.Running => MaterialIconKind.PlayCircleOutline,
            ReviewExecutionStatus.Paused => MaterialIconKind.PauseCircleOutline,
            ReviewExecutionStatus.ReadyForTriage => MaterialIconKind.AccountAlertOutline,
            ReviewExecutionStatus.Publishing => MaterialIconKind.CloudUploadOutline,
            ReviewExecutionStatus.Published => MaterialIconKind.CheckCircleOutline,
            ReviewExecutionStatus.Failed => MaterialIconKind.AlertCircleOutline,
            ReviewExecutionStatus.Cancelled => MaterialIconKind.CloseCircleOutline,
            _ => MaterialIconKind.CircleOutline,
        };
    }

    public static IBrush Brush(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Queued or ReviewExecutionStatus.Publishing => ThemeBrushes.StatusInfo,
            ReviewExecutionStatus.Running or ReviewExecutionStatus.Published => ThemeBrushes.StatusSuccess,
            ReviewExecutionStatus.ReadyForTriage => ThemeBrushes.StatusWarning,
            ReviewExecutionStatus.Failed => ThemeBrushes.StatusDanger,
            _ => ThemeBrushes.StatusNeutral,
        };
    }

    public static string PrimaryActionText(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running => Localization.Reviews.Pause,
            ReviewExecutionStatus.Paused => Localization.Reviews.Resume,
            ReviewExecutionStatus.Failed => Localization.Reviews.Retry,
            ReviewExecutionStatus.ReadyForTriage or ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled =>
                Localization.Reviews.ReReview,
            _ => Localization.Reviews.Start,
        };
    }

    public static MaterialIconKind PrimaryActionIcon(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running => MaterialIconKind.Pause,
            ReviewExecutionStatus.ReadyForTriage or ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled =>
                MaterialIconKind.Refresh,
            _ => MaterialIconKind.Play,
        };
    }

    public static IBrush PrimaryActionBrush(ReviewExecutionStatus status)
    {
        return status switch
        {
            ReviewExecutionStatus.Queued or ReviewExecutionStatus.Running => ThemeBrushes.StatusWarning,
            ReviewExecutionStatus.ReadyForTriage or ReviewExecutionStatus.Published or ReviewExecutionStatus.Cancelled =>
                ThemeBrushes.StatusInfo,
            _ => ThemeBrushes.StatusSuccess,
        };
    }

    public static bool CanCancel(ReviewExecutionStatus status)
    {
        return status is ReviewExecutionStatus.Queued
            or ReviewExecutionStatus.Running
            or ReviewExecutionStatus.Paused
            or ReviewExecutionStatus.ReadyForTriage
            or ReviewExecutionStatus.Failed;
    }

    public static bool CanRunPrimary(ReviewExecutionStatus status)
    {
        return status != ReviewExecutionStatus.Publishing;
    }
}