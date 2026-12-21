// -----------------------------------------------------------------------
// <copyright file="ChatDecisionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop.Models;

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

    public bool CanRevise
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
            return Decision.State is ChatDecisionState.Approved or ChatDecisionState.Failed or ChatDecisionState.Reconcile;
        }
    }

    public bool HasIssue
    {
        get
        {
            return Decision.Issue is not null;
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
}