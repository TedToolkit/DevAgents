// -----------------------------------------------------------------------
// <copyright file="NotificationEventClassifier.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

internal static class NotificationEventClassifier
{
    public static NotificationEventCategory Classify(AgentActivityMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.Attention == AgentActivityAttention.ActionRequired)
        {
            return NotificationEventCategory.ActionRequired;
        }

        return message.EventKind switch
        {
            AgentActivityEventKind.ProposalPendingApproval
                or AgentActivityEventKind.IssueAnalysisNeedsInput
                or AgentActivityEventKind.TaskPreparationNeedsInput
                or AgentActivityEventKind.TaskPreparationNeedsConfirmation
                or AgentActivityEventKind.TaskValidationNeedsConfirmation
                or AgentActivityEventKind.TaskRecoveryNeedsAttention => NotificationEventCategory.ActionRequired,
            AgentActivityEventKind.TaskFailed
                or AgentActivityEventKind.TaskPreparationFailed
                or AgentActivityEventKind.IssueAnalysisFailed => NotificationEventCategory.TaskFailed,
            AgentActivityEventKind.TaskCompleted => NotificationEventCategory.TaskCompleted,
            _ => NotificationEventCategory.Informational,
        };
    }

    public static bool IsCategoryAllowed(
        NotificationSettings settings,
        in Guid projectStateId,
        NotificationEventCategory category)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.Enabled || category == NotificationEventCategory.None)
        {
            return false;
        }

        var overrideMode = NotificationProjectOverrideMode.Inherit;
        if (projectStateId != Guid.Empty
            && settings.ProjectOverrides is not null
            && settings.ProjectOverrides.TryGetValue(projectStateId, out var configured))
        {
            overrideMode = configured;
        }

        return overrideMode switch
        {
            NotificationProjectOverrideMode.Muted => false,
            NotificationProjectOverrideMode.ActionRequiredOnly =>
                category is NotificationEventCategory.ActionRequired or NotificationEventCategory.OperationalBlocker,
            _ => (settings.EnabledCategories & category) != 0,
        };
    }
}