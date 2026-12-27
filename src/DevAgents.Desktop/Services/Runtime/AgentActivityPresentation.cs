// -----------------------------------------------------------------------
// <copyright file="AgentActivityPresentation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Collections;
using Avalonia.Media.Imaging;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.Services;

internal static class AgentActivityPresentation
{
    public static AgentActivityItem CreateItem(AgentActivityMessage message, Bitmap? projectAvatar)
    {
        var projectName = ShortProjectName(message.Target.ProjectName);
        var objectRef = FormatObjectReference(message.Target);
        var roleLabel = LocalizeRole(message.AgentRole);
        var (actionLabel, primaryText, codeDetail) = BuildStructuredParts(message);
        var summary = LocalizeSummary(message);
        var now = DateTimeOffset.Now;
        var localTime = message.Timestamp.ToLocalTime();
        var timestamp = FormatTimestamp(message.Timestamp, now);
        var tooltipTime = FormatTooltipTime(localTime, now.ToLocalTime());
        var fullTimestamp = localTime.ToString("g", CultureInfo.CurrentCulture);
        var ticker = BuildTickerText(actionLabel, primaryText, summary);
        var tooltip = string.IsNullOrEmpty(objectRef)
            ? Localization.Activity.TooltipSentence(
                role: roleLabel,
                summary: summary,
                project: projectName,
                time: tooltipTime)
            : Localization.Activity.TooltipSentenceWithRef(
                role: roleLabel,
                summary: summary,
                project: projectName,
                target: objectRef,
                time: tooltipTime);
        var canNavigate = !string.IsNullOrWhiteSpace(message.Target.WorkspaceRoot)
            && message.Attention != AgentActivityAttention.Superseded;
        return new(
            message,
            projectName,
            objectRef,
            roleLabel,
            actionLabel,
            primaryText,
            codeDetail,
            summary,
            timestamp,
            fullTimestamp,
            ticker,
            tooltip,
            ResolveProjectIcon(message.Target.Project.Provider),
            ResolveRoleIcon(message.AgentRole),
            ResolveActionIcon(message.EventKind),
            projectAvatar,
            canNavigate);
    }

    public static string FormatTimestamp(in DateTimeOffset timestamp, in DateTimeOffset now)
    {
        var local = timestamp.ToLocalTime();
        var current = now.ToLocalTime();
        var elapsed = current - local;
        if (elapsed < TimeSpan.FromSeconds(5))
        {
            return Localization.Activity.TimeJustNow;
        }

        if (elapsed < TimeSpan.FromMinutes(1))
        {
            return Localization.Activity.TimeSecondsAgo(((int)elapsed.TotalSeconds).ToString(CultureInfo.CurrentCulture));
        }

        if (elapsed < TimeSpan.FromHours(1))
        {
            return Localization.Activity.TimeMinutesAgo(((int)elapsed.TotalMinutes).ToString(CultureInfo.CurrentCulture));
        }

        if (local.Date == current.Date)
        {
            return local.ToString("HH:mm", CultureInfo.CurrentCulture);
        }

        return local.Year == current.Year
            ? local.ToString("MM/dd", CultureInfo.CurrentCulture)
            : local.ToString("yyyy/MM/dd", CultureInfo.CurrentCulture);
    }

    private static string FormatTooltipTime(in DateTimeOffset local, in DateTimeOffset current)
    {
        if (local.Date == current.Date)
        {
            return local.ToString("HH:mm", CultureInfo.CurrentCulture);
        }

        return local.Year == current.Year
            ? local.ToString("MM/dd HH:mm", CultureInfo.CurrentCulture)
            : local.ToString("yyyy/MM/dd HH:mm", CultureInfo.CurrentCulture);
    }

    public static bool MatchesSearch(AgentActivityItem item, string query)
    {
        return item.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ObjectReference.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.AgentRoleLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.ActionLabel.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.PrimaryText.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.CodeDetail.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Summary.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public static void Reconcile(AvaloniaList<AgentActivityItem> target, IReadOnlyList<AgentActivityItem> desired)
    {
        var desiredIds = desired.Select(item => item.Message.Id).ToHashSet();
        for (var index = target.Count - 1; index >= 0; index--)
        {
            if (!desiredIds.Contains(target[index].Message.Id))
            {
                target.RemoveAt(index);
            }
        }

        var indexById = new Dictionary<Guid, int>(target.Count);
        for (var index = 0; index < target.Count; index++)
        {
            indexById[target[index].Message.Id] = index;
        }

        for (var index = 0; index < desired.Count; index++)
        {
            var item = desired[index];
            var id = item.Message.Id;
            if (index < target.Count && target[index].Message.Id == id)
            {
                if (!Equals(target[index], item))
                {
                    target[index] = item;
                }

                continue;
            }

            if (indexById.TryGetValue(id, out var existingIndex) && existingIndex > index)
            {
                target.Move(existingIndex, index);
                if (!Equals(target[index], item))
                {
                    target[index] = item;
                }

                for (var update = index; update <= existingIndex; update++)
                {
                    indexById[target[update].Message.Id] = update;
                }

                continue;
            }

            target.Insert(index, item);
            for (var update = index; update < target.Count; update++)
            {
                indexById[target[update].Message.Id] = update;
            }
        }
    }

    private static string BuildTickerText(string actionLabel, string primaryText, string summary)
    {
        if (!string.IsNullOrWhiteSpace(primaryText))
        {
            return primaryText;
        }

        return string.IsNullOrWhiteSpace(actionLabel) ? summary : actionLabel;
    }

    private static (string ActionLabel, string PrimaryText, string CodeDetail) BuildStructuredParts(AgentActivityMessage message)
    {
        var title = message.SubjectTitle?.Trim() ?? "";
        var count = (message.Count ?? 0).ToString(CultureInfo.CurrentCulture);
        var stage = message.Detail?.Trim() ?? "";
        var actionLabel = message.EventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => Localization.Activity.ActionGenerated,
            AgentActivityEventKind.IssueAnalysisNeedsInput => Localization.Activity.ActionNeedsClarification,
            AgentActivityEventKind.IssueAnalysisFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.TasksPrepared => Localization.Activity.ActionPreparedCount(count),
            AgentActivityEventKind.TaskPreparationNeedsInput => Localization.Activity.ActionNeedsClarification,
            AgentActivityEventKind.TaskPreparationNeedsConfirmation => Localization.Activity.ActionNeedsConfirmation,
            AgentActivityEventKind.TaskPreparationCanceled => Localization.Activity.ActionCanceled,
            AgentActivityEventKind.TaskPreparationFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.TaskValidationPassed => Localization.Activity.ActionValidated,
            AgentActivityEventKind.TaskValidationNeedsConfirmation => Localization.Activity.ActionNeedsConfirmation,
            AgentActivityEventKind.TaskStarted => Localization.Activity.ActionStarted,
            AgentActivityEventKind.TaskPaused => Localization.Activity.ActionPaused,
            AgentActivityEventKind.TaskResumed => Localization.Activity.ActionResumed,
            AgentActivityEventKind.TaskCanceled => Localization.Activity.ActionCanceled,
            AgentActivityEventKind.TaskRetried => Localization.Activity.ActionRetried,
            AgentActivityEventKind.TaskCompleted => Localization.Activity.ActionCompleted,
            AgentActivityEventKind.TaskFailed => Localization.Activity.ActionFailed,
            AgentActivityEventKind.ProposalPendingApproval => Localization.Activity.ActionNeedsApproval,
            AgentActivityEventKind.ProposalApproved => Localization.Activity.ActionApproved,
            AgentActivityEventKind.ProposalRejected => Localization.Activity.ActionRejected,
            AgentActivityEventKind.ProposalSuperseded => Localization.Activity.ActionSuperseded,
            AgentActivityEventKind.ChatReplyReceived => Localization.Activity.ActionReplied,
            AgentActivityEventKind.TaskResumedAfterRestart => Localization.Activity.ActionResumed,
            AgentActivityEventKind.TaskRecoveryNeedsAttention => Localization.Activity.ActionRecovery,
            _ => "",
        };
        var primaryText = message.EventKind == AgentActivityEventKind.ChatReplyReceived && string.IsNullOrEmpty(title)
            ? Localization.Activity.ActionChatLabel
            : title;
        return (actionLabel, primaryText, stage);
    }

    private static MaterialIconKind ResolveProjectIcon(RepositoryPlatform provider)
    {
        return provider switch
        {
            RepositoryPlatform.GitHub => MaterialIconKind.Github,
            RepositoryPlatform.GitLab => MaterialIconKind.Gitlab,
            _ => MaterialIconKind.FolderOutline,
        };
    }

    private static MaterialIconKind ResolveRoleIcon(AgentActivityRole role)
    {
        return role switch
        {
            AgentActivityRole.Coordinator => MaterialIconKind.AccountTieOutline,
            AgentActivityRole.Architect => MaterialIconKind.CompassOutline,
            AgentActivityRole.Planner => MaterialIconKind.FormatListChecks,
            AgentActivityRole.Implementer => MaterialIconKind.CodeBraces,
            AgentActivityRole.Reviewer => MaterialIconKind.EyeCheckOutline,
            AgentActivityRole.Discovery => MaterialIconKind.Telescope,
            _ => MaterialIconKind.RobotOutline,
        };
    }

    private static MaterialIconKind ResolveActionIcon(AgentActivityEventKind eventKind)
    {
        return eventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => MaterialIconKind.FileDocumentCheckOutline,
            AgentActivityEventKind.IssueAnalysisNeedsInput
                or AgentActivityEventKind.TaskPreparationNeedsInput => MaterialIconKind.CommentQuestionOutline,
            AgentActivityEventKind.IssueAnalysisFailed
                or AgentActivityEventKind.TaskPreparationFailed
                or AgentActivityEventKind.TaskFailed => MaterialIconKind.AlertCircleOutline,
            AgentActivityEventKind.TasksPrepared => MaterialIconKind.PlaylistCheck,
            AgentActivityEventKind.TaskPreparationNeedsConfirmation
                or AgentActivityEventKind.TaskValidationNeedsConfirmation => MaterialIconKind.ClipboardAlertOutline,
            AgentActivityEventKind.TaskPreparationCanceled => MaterialIconKind.Cancel,
            AgentActivityEventKind.TaskValidationPassed => MaterialIconKind.ClipboardCheckOutline,
            AgentActivityEventKind.TaskStarted => MaterialIconKind.PlayCircleOutline,
            AgentActivityEventKind.TaskPaused => MaterialIconKind.PauseCircleOutline,
            AgentActivityEventKind.TaskResumed => MaterialIconKind.PlayOutline,
            AgentActivityEventKind.TaskCanceled => MaterialIconKind.Cancel,
            AgentActivityEventKind.TaskRetried => MaterialIconKind.Refresh,
            AgentActivityEventKind.TaskCompleted => MaterialIconKind.CheckCircleOutline,
            AgentActivityEventKind.ProposalPendingApproval => MaterialIconKind.Gavel,
            AgentActivityEventKind.ProposalApproved => MaterialIconKind.CheckDecagramOutline,
            AgentActivityEventKind.ProposalRejected => MaterialIconKind.CloseCircleOutline,
            AgentActivityEventKind.ProposalSuperseded => MaterialIconKind.History,
            AgentActivityEventKind.ChatReplyReceived => MaterialIconKind.MessageReplyTextOutline,
            AgentActivityEventKind.TaskResumedAfterRestart => MaterialIconKind.Restart,
            AgentActivityEventKind.TaskRecoveryNeedsAttention => MaterialIconKind.AlertOutline,
            _ => MaterialIconKind.InformationOutline,
        };
    }

    internal static string ShortProjectName(string fullName)
    {
        var slash = fullName.LastIndexOf('/', StringComparison.Ordinal);
        return slash >= 0 && slash < fullName.Length - 1 ? fullName[(slash + 1)..] : fullName;
    }

    private static string FormatObjectReference(AgentActivityTarget target)
    {
        if (target.ObjectKind is not { } kind || target.ObjectId is not { } id)
        {
            return "";
        }

        var prefix = kind switch
        {
            ProjectObjectKind.Issue => "#",
            ProjectObjectKind.Task => "&",
            ProjectObjectKind.Review => "!",
            _ => "",
        };
        return $"{prefix}{Math.Abs(id)}";
    }

    private static string LocalizeRole(AgentActivityRole role)
    {
        return role switch
        {
            AgentActivityRole.Coordinator => Localization.Activity.RoleCoordinator,
            AgentActivityRole.Architect => Localization.Activity.RoleArchitect,
            AgentActivityRole.Planner => Localization.Activity.RolePlanner,
            AgentActivityRole.Implementer => Localization.Activity.RoleImplementer,
            AgentActivityRole.Reviewer => Localization.Activity.RoleReviewer,
            AgentActivityRole.Discovery => Localization.Activity.RoleDiscovery,
            _ => Localization.Activity.RoleSystem,
        };
    }

    private static string LocalizeSummary(AgentActivityMessage message)
    {
        var title = message.SubjectTitle ?? "";
        var count = (message.Count ?? 0).ToString(CultureInfo.CurrentCulture);
        var stage = message.Detail ?? "";
        return message.EventKind switch
        {
            AgentActivityEventKind.IssueDefinitionGenerated => Localization.Activity.EventIssueDefinitionGenerated(title),
            AgentActivityEventKind.IssueAnalysisNeedsInput => Localization.Activity.EventIssueAnalysisNeedsInput(count, title),
            AgentActivityEventKind.IssueAnalysisFailed => Localization.Activity.EventIssueAnalysisFailed(title),
            AgentActivityEventKind.TasksPrepared => Localization.Activity.EventTasksPrepared(count),
            AgentActivityEventKind.TaskPreparationNeedsInput => Localization.Activity.EventTaskPreparationNeedsInput(count),
            AgentActivityEventKind.TaskPreparationNeedsConfirmation => Localization.Activity.EventTaskPreparationNeedsConfirmation(count),
            AgentActivityEventKind.TaskPreparationCanceled => Localization.Activity.EventTaskPreparationCanceled(count),
            AgentActivityEventKind.TaskPreparationFailed => Localization.Activity.EventTaskPreparationFailed,
            AgentActivityEventKind.TaskValidationPassed => Localization.Activity.EventTaskValidationPassed(title),
            AgentActivityEventKind.TaskValidationNeedsConfirmation =>
                Localization.Activity.EventTaskValidationNeedsConfirmation(count, title),
            AgentActivityEventKind.TaskStarted => Localization.Activity.EventTaskStarted(title),
            AgentActivityEventKind.TaskPaused => Localization.Activity.EventTaskPaused(title),
            AgentActivityEventKind.TaskResumed => Localization.Activity.EventTaskResumed(title),
            AgentActivityEventKind.TaskCanceled => Localization.Activity.EventTaskCanceled(title),
            AgentActivityEventKind.TaskRetried => Localization.Activity.EventTaskRetried(title),
            AgentActivityEventKind.TaskCompleted => Localization.Activity.EventTaskCompleted(title),
            AgentActivityEventKind.TaskFailed => Localization.Activity.EventTaskFailed(title),
            AgentActivityEventKind.ProposalPendingApproval => Localization.Activity.EventProposalPendingApproval(title),
            AgentActivityEventKind.ProposalApproved => Localization.Activity.EventProposalApproved(title),
            AgentActivityEventKind.ProposalRejected => Localization.Activity.EventProposalRejected(title),
            AgentActivityEventKind.ProposalSuperseded => Localization.Activity.EventProposalSuperseded(title),
            AgentActivityEventKind.ChatReplyReceived => Localization.Activity.EventChatReplyReceived,
            AgentActivityEventKind.TaskResumedAfterRestart => Localization.Activity.EventTaskResumedAfterRestart(stage, title),
            AgentActivityEventKind.TaskRecoveryNeedsAttention => Localization.Activity.EventTaskRecoveryNeedsAttention(stage, title),
            _ => title,
        };
    }
}