// -----------------------------------------------------------------------
// <copyright file="ChatDecisionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record ChatDecisionItem(ChatDecision Decision, string Destination)
{
    public string Status
    {
        get
        {
            return Decision.State switch
            {
                ChatDecisionState.Pending => Localization.Chat.Pending,
                ChatDecisionState.Rejected => Localization.Chat.Rejected,
                ChatDecisionState.Superseded => Localization.Chat.Superseded,
                ChatDecisionState.Stale => Localization.Chat.Stale,
                ChatDecisionState.Approved => Localization.Chat.Approved,
                ChatDecisionState.Completed => Localization.Chat.Completed,
                ChatDecisionState.Failed => Localization.Chat.Failed,
                ChatDecisionState.Reconcile => Localization.Chat.Reconcile,
                _ => Decision.State.ToString(),
            };
        }
    }

    public string Version
    {
        get
        {
            return $"r{Decision.Revision}";
        }
    }

    public bool CanDecide
    {
        get
        {
            return Decision.State == ChatDecisionState.Pending;
        }
    }

    public bool CanRetry
    {
        get
        {
            return Decision.CanRetry();
        }
    }

    public bool HasIssue
    {
        get
        {
            return Decision.Issue is not null;
        }
    }

    public IReadOnlyList<string> Labels
    {
        get
        {
            return Decision.Labels ?? [];
        }
    }

    public bool HasLabels
    {
        get
        {
            return Labels.Count > 0;
        }
    }

    public string? Milestone
    {
        get
        {
            return string.IsNullOrWhiteSpace(Decision.Milestone) ? null : Decision.Milestone;
        }
    }

    public bool HasMilestone
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Decision.Milestone);
        }
    }

    public string OpenIssueLabel
    {
        get
        {
            return Decision.Context.Project.Provider == RepositoryPlatform.GitLab
                ? Localization.Issues.OpenOnGitLab
                : Localization.Issues.OpenOnGitHub;
        }
    }

    public bool HasDistinctDestination
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Decision.Destination) && Decision.Destination != Destination;
        }
    }

    public bool HasDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Decision.Diagnostic);
        }
    }

    public bool IsLongBody
    {
        get
        {
            return ChatMessageItem.IsLongMarkdown(Decision.Markdown, minLength: 360, minLineBreaks: 7);
        }
    }

    public double BodyMaxHeight
    {
        get
        {
            return IsLongBody ? 150 : double.PositiveInfinity;
        }
    }

    public string ExpandButtonText
    {
        get
        {
            return CanDecide ? Localization.Chat.ExpandAndAnswer : Localization.Chat.ExpandMessage;
        }
    }

    public string ExpandBadgeText
    {
        get
        {
            return CanDecide ? Localization.Chat.QuestionPendingBadge : Status;
        }
    }

    public string DecidedSummaryText
    {
        get
        {
            if (CanDecide)
            {
                return "";
            }

            return HasDiagnostic ? $"{Status} — {Decision.Diagnostic}" : Status;
        }
    }
}