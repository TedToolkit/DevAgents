// -----------------------------------------------------------------------
// <copyright file="ChatProposal.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;

namespace DevAgents.Application.Chat;

public sealed record ChatProposal(ChatDecision Decision, string PayloadDigest, string ContextDigest, Guid SourceMessageId,
    string? Objective = null, string? OperationMarker = null, string? IssueTitle = null, string? IssueBody = null,
    TaskRevisionDraft? TaskRevision = null,
    DateTimeOffset? ApprovedAt = null, string? RunId = null, string? TargetBranch = null,
    IReadOnlyList<string>? IssueLabels = null, string? IssueMilestone = null)
{
    internal bool IsValid()
    {
        return Decision.Id != Guid.Empty && Decision.Revision > 0 && Enum.IsDefined(Decision.Kind) && Enum.IsDefined(Decision.State)
            && SourceMessageId != Guid.Empty
            && !string.IsNullOrWhiteSpace(Decision.Title) && !string.IsNullOrWhiteSpace(Decision.Markdown)
            && !string.IsNullOrWhiteSpace(PayloadDigest) && !string.IsNullOrWhiteSpace(ContextDigest)
            && ValidDecisionState()
            && (Decision.Kind == ChatDecisionKind.PublishIssue
                ? TaskRevision is null && !string.IsNullOrWhiteSpace(Objective) && ValidIssue()
                : Objective is null && OperationMarker is null && IssueTitle is null && IssueBody is null
                    && TaskRevision is { } revision && revision.Scope == Decision.Context
                    && revision.PayloadDigest == PayloadDigest && revision.ContextDigest == ContextDigest
                    && TaskRevisionProof.PayloadDigest(revision) == PayloadDigest
                    && Decision.Title == revision.Definition.Title
                    && Decision.Markdown == TaskRevisionPreview.Markdown(revision.Definition, revision.LegacyTaskIds));
    }

    private bool ValidDecisionState()
    {
        var approved = ApprovedAt is { } at && at != default;
        return Decision.State switch
        {
            ChatDecisionState.Pending or ChatDecisionState.Rejected or ChatDecisionState.Superseded
                => ApprovedAt is null && Decision.Issue is null,
            ChatDecisionState.Approved or ChatDecisionState.Failed or ChatDecisionState.Stale => approved && Decision.Issue is null,
            ChatDecisionState.Reconcile => approved && Decision.Kind == ChatDecisionKind.PublishIssue && Decision.Issue is null,
            ChatDecisionState.Completed when Decision.Kind == ChatDecisionKind.PublishIssue
                => (ApprovedAt is null || approved) && Decision.Issue is { Id: > 0, Number: > 0, Url.IsAbsoluteUri: true, },
            ChatDecisionState.Completed => approved && Decision.Issue is null,
            _ => false,
        };
    }

    internal bool PreservesHistory(ChatProposal next)
    {
        if (this == next)
        {
            return true;
        }

        var (before, after) = (Decision.State, next.Decision.State);
        var validTransition = before switch
        {
            ChatDecisionState.Pending => after is ChatDecisionState.Rejected or ChatDecisionState.Superseded or ChatDecisionState.Approved,
            ChatDecisionState.Approved or ChatDecisionState.Failed => after is ChatDecisionState.Failed or ChatDecisionState.Stale
                or ChatDecisionState.Reconcile or ChatDecisionState.Completed,
            ChatDecisionState.Reconcile => after is ChatDecisionState.Reconcile or ChatDecisionState.Completed or ChatDecisionState.Failed,
            _ => false,
        };
        var mayApprove = before == ChatDecisionState.Pending && after == ChatDecisionState.Approved;
        if (!validTransition || (mayApprove ? next.ApprovedAt is null : ApprovedAt != next.ApprovedAt)
            || (after != ChatDecisionState.Completed && next.Decision.Issue != Decision.Issue))
        {
            return false;
        }

        var possible = this with
        {
            ApprovedAt = next.ApprovedAt,
            Decision = Decision with { State = after, Diagnostic = next.Decision.Diagnostic, Issue = next.Decision.Issue, },
        };
        return possible == next;
    }

    private bool ValidIssue()
    {
        if (ApprovedAt is null && Decision is { State: ChatDecisionState.Completed, Issue: { } existing, })
        {
            return OperationMarker is null && IssueTitle is null && IssueBody is null
                && existing.Id > 0 && existing.Number > 0 && existing.Url is { IsAbsoluteUri: true, }
                && Decision.Title == existing.Title
                && Decision.Markdown == (string.IsNullOrWhiteSpace(existing.Body) ? "No Issue description." : existing.Body)
                && !string.IsNullOrWhiteSpace(Decision.Destination)
                && PayloadDigest == IssuePublication.PayloadDigest(existing.Title, existing.Body ?? "");
        }

        var labelsMatch = (Decision.Labels is not { Count: > 0, } && IssueLabels is not { Count: > 0, })
            || (Decision.Labels is not null && IssueLabels is not null
                && Decision.Labels.SequenceEqual(IssueLabels, StringComparer.Ordinal));
        var milestoneMatch = string.Equals(
            string.IsNullOrWhiteSpace(Decision.Milestone) ? null : Decision.Milestone,
            string.IsNullOrWhiteSpace(IssueMilestone) ? null : IssueMilestone,
            StringComparison.Ordinal);
        return OperationMarker == IssuePublication.OperationMarker(Decision.Id, Decision.Revision)
            && !string.IsNullOrWhiteSpace(IssueTitle) && !string.IsNullOrWhiteSpace(IssueBody)
            && Decision.Title == IssueTitle && Decision.Markdown == IssueBody && !string.IsNullOrWhiteSpace(Decision.Destination)
            && labelsMatch
            && milestoneMatch
            && IssueBody.Contains(OperationMarker, StringComparison.Ordinal)
            && IssueBody.Contains(IssuePublication.GoalMarker(Objective!), StringComparison.Ordinal)
            && PayloadDigest == IssuePublication.PayloadDigest(IssueTitle, IssueBody, IssueLabels, IssueMilestone);
    }
}