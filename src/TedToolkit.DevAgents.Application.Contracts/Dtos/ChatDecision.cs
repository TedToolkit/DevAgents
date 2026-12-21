// -----------------------------------------------------------------------
// <copyright file="ChatDecision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ChatDecision(Guid Id, int Revision, ChatContext Context, ChatDecisionKind Kind, ChatDecisionState State,
    string Title, string Markdown, string? Diagnostic = null, NativeIssue? Issue = null, string? Destination = null)
{
    public bool RequiresAttention()
    {
        return State == ChatDecisionState.Pending || CanRetry();
    }

    public bool CanRetry()
    {
        return State is ChatDecisionState.Approved or ChatDecisionState.Failed or ChatDecisionState.Reconcile;
    }
}