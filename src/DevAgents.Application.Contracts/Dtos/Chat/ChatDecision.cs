// -----------------------------------------------------------------------
// <copyright file="ChatDecision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ChatDecision(Guid Id, int Revision, ChatContext Context, ChatDecisionKind Kind, ChatDecisionState State,
    string Title, string Markdown, string? Diagnostic = null, NativeIssue? Issue = null, string? Destination = null,
    IReadOnlyList<string>? Labels = null, string? Milestone = null)
{
    public bool RequiresAttention()
    {
        return State == ChatDecisionState.Pending || CanRetry();
    }

    public bool CanRetry()
    {
        // A retry can finish an approved operation, including reconciliation without another write.
        return ChatDecisionMachine.Transitions.Allows(State, ChatDecisionState.Completed);
    }
}