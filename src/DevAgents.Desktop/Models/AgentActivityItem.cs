// -----------------------------------------------------------------------
// <copyright file="AgentActivityItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record AgentActivityItem(
    AgentActivityMessage Message,
    string ProjectName,
    string ObjectReference,
    string AgentRoleLabel,
    string ActionLabel,
    string PrimaryText,
    string CodeDetail,
    string Summary,
    string TimestampLabel,
    string FullTimestampLabel,
    string TickerText,
    string TooltipText,
    string AttentionBadgeLabel,
    MaterialIconKind StatusIcon,
    MaterialIconKind ProjectIcon,
    MaterialIconKind RoleIcon,
    MaterialIconKind ActionIcon,
    Bitmap? ProjectAvatar,
    bool CanNavigate)
{
    public bool HasObjectReference
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ObjectReference);
        }
    }

    public bool HasProjectAvatar
    {
        get
        {
            return ProjectAvatar is not null;
        }
    }

    public bool HasActionLabel
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ActionLabel);
        }
    }

    public bool HasPrimaryText
    {
        get
        {
            return !string.IsNullOrWhiteSpace(PrimaryText);
        }
    }

    public bool HasCodeDetail
    {
        get
        {
            return !string.IsNullOrWhiteSpace(CodeDetail);
        }
    }

    public bool HasBodyRow
    {
        get
        {
            return HasPrimaryText || HasCodeDetail;
        }
    }

    public string DisplayText
    {
        get
        {
            if (HasPrimaryText)
            {
                return PrimaryText;
            }

            return HasActionLabel ? ActionLabel : Summary;
        }
    }

    public bool IsActionRequired
    {
        get
        {
            return Message.Attention == AgentActivityAttention.ActionRequired;
        }
    }

    public bool IsResolved
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Resolved;
        }
    }

    public bool IsSuperseded
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Superseded;
        }
    }

    public bool IsInformational
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Informational;
        }
    }

    public bool IsUnread
    {
        get
        {
            return !Message.IsRead;
        }
    }

    public bool IsSample
    {
        get
        {
            return Message.IsSample;
        }
    }

    public bool HasAttentionBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AttentionBadgeLabel);
        }
    }

    public bool IsSuccessAccent
    {
        get
        {
            return Message.EventKind is AgentActivityEventKind.TaskCompleted
                or AgentActivityEventKind.ProposalApproved
                or AgentActivityEventKind.IssueDefinitionGenerated
                or AgentActivityEventKind.TasksPrepared;
        }
    }

    public bool IsWarningAccent
    {
        get
        {
            return Message.EventKind is AgentActivityEventKind.ProposalPendingApproval
                or AgentActivityEventKind.IssueAnalysisNeedsInput
                or AgentActivityEventKind.TaskPreparationNeedsInput
                or AgentActivityEventKind.TaskRecoveryNeedsAttention
                or AgentActivityEventKind.TaskPaused;
        }
    }

    public bool IsDangerAccent
    {
        get
        {
            return Message.EventKind is AgentActivityEventKind.TaskFailed
                or AgentActivityEventKind.TaskPreparationFailed
                or AgentActivityEventKind.IssueAnalysisFailed
                or AgentActivityEventKind.ProposalRejected
                or AgentActivityEventKind.TaskCanceled;
        }
    }

    public bool IsInfoAccent
    {
        get
        {
            return Message.EventKind is AgentActivityEventKind.TaskStarted
                or AgentActivityEventKind.TaskResumed
                or AgentActivityEventKind.TaskRetried
                or AgentActivityEventKind.TaskResumedAfterRestart
                or AgentActivityEventKind.ChatReplyReceived;
        }
    }
}