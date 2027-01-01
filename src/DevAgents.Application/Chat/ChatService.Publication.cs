// -----------------------------------------------------------------------
// <copyright file="ChatService.Publication.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;

using DevAgents.Agents.Chat;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
    public async Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
        CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var proposal = Current(claim.Data, context, proposalId, revision);
            var machine = new ChatDecisionMachine(proposal.Decision.State);
            var result = approve
                ? await machine.TryApproveAsync().ConfigureAwait(false)
                : await machine.TryRejectAsync().ConfigureAwait(false);
            if (!result.Succeeded)
            {
                if (approve ? proposal.ApprovedAt is null : proposal.Decision.State != ChatDecisionState.Rejected)
                {
                    throw new InvalidOperationException("This decision has already been resolved.");
                }
            }
            else if (approve)
            {
                proposal = proposal with
                {
                    ApprovedAt = time.GetUtcNow(),
                    Decision = proposal.Decision with { State = result.Destination, },
                };
                await ReplaceAsync(claim, proposal, cancellationToken).ConfigureAwait(false);
                await ExecuteApprovedAsync(claim, proposal, cancellationToken).ConfigureAwait(false);
                await PublishDecisionOutcomeAsync(context, proposal, true, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await UpdateAsync(claim, proposal, result.Destination, "Rejected by owner.", cancellationToken)
                    .ConfigureAwait(false);
                await PublishDecisionOutcomeAsync(context, proposal, false, cancellationToken).ConfigureAwait(false);
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var proposal = Current(claim.Data, context, proposalId, revision);
            if (proposal.ApprovedAt is null || (!proposal.Decision.CanRetry() && proposal.Decision.State != ChatDecisionState.Completed))
            {
                throw new InvalidOperationException("Retry requires a current approved decision.");
            }

            if (proposal.Decision.State != ChatDecisionState.Completed)
            {
                await ExecuteApprovedAsync(claim, proposal, cancellationToken).ConfigureAwait(false);
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task AddReuseAsync(IChatProjectClaim claim, ChatContext context, CapturedEvidence evidence, string objective,
        Guid id, int revision, Guid ownerMessageId, ChatProposal? prior, NativeIssue issue, string? runId,
        CancellationToken cancellationToken)
    {
        await workspace.CheckChatTextAsync(context, IssueText(issue), cancellationToken).ConfigureAwait(false);
        var markdown = string.IsNullOrWhiteSpace(issue.Body) ? "No Issue description." : issue.Body;
        var decision = new ChatDecision(id, revision, context, ChatDecisionKind.PublishIssue, ChatDecisionState.Completed,
            issue.Title, markdown, "Reused existing native Issue.", issue, evidence.Project.Destination);
        var proposal = new ChatProposal(decision, IssuePublication.PayloadDigest(issue.Title, issue.Body ?? ""),
            evidence.Digest, ownerMessageId, objective, RunId: runId);
        await AddProposalAsync(claim, proposal, prior, cancellationToken).ConfigureAwait(false);
    }

    private AgentActivityTarget CreateChatTarget(ChatContext context, Guid? proposalId = null, int? proposalRevision = null,
        bool openChat = false)
    {
        var (kind, id) = context switch
        {
            { TaskId: { } taskId, } => ((ProjectObjectKind?)ProjectObjectKind.Task, (int?)taskId),
            { IssueId: { } issueId, } => ((ProjectObjectKind?)ProjectObjectKind.Issue, (int?)issueId),
            { ReviewId: { } reviewId, } => ((ProjectObjectKind?)ProjectObjectKind.Review, (int?)reviewId),
            _ => (null, null),
        };
        return AgentActivityPublisher.CreateTarget(
            workspace.State,
            context.Project,
            context.WorkspaceId,
            kind,
            id,
            preparationId: context.PreparationId,
            proposalId: proposalId,
            proposalRevision: proposalRevision,
            openChat: openChat);
    }

    private Task PublishPendingProposalAsync(ChatContext context, ChatDecision decision, AgentActivityRole role,
        in CancellationToken cancellationToken)
    {
        var key = $"proposal:{context.WorkspaceId}:{decision.Id}";
        return AgentActivityPublisher.TryPublishAsync(
            activity,
            role,
            AgentActivityEventKind.ProposalPendingApproval,
            AgentActivityAttention.ActionRequired,
            CreateChatTarget(context, decision.Id, decision.Revision, openChat: true),
            time,
            replacementKey: key,
            subjectTitle: decision.Title,
            cancellationToken: cancellationToken);
    }

    private async Task PublishDecisionOutcomeAsync(ChatContext context, ChatProposal proposal, bool approved,
        CancellationToken cancellationToken)
    {
        var key = $"proposal:{context.WorkspaceId}:{proposal.Decision.Id}";
        await AgentActivityPublisher.TryResolveAsync(activity, key, AgentActivityAttention.Resolved, cancellationToken)
            .ConfigureAwait(false);
        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.System,
            approved ? AgentActivityEventKind.ProposalApproved : AgentActivityEventKind.ProposalRejected,
            AgentActivityAttention.Informational,
            CreateChatTarget(context, proposal.Decision.Id, proposal.Decision.Revision, openChat: true),
            time,
            subjectTitle: proposal.Decision.Title,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task ExecuteApprovedAsync(IChatProjectClaim claim, ChatProposal proposal, CancellationToken cancellationToken)
    {
        var decision = proposal.Decision;
        var effect = decision.Kind == ChatDecisionKind.PublishIssue
            ? AgentEffect.WriteRemoteIssueOrComment : AgentEffect.ReviseTaskDefinition;
        var receipt = new OwnerApprovalReceipt(decision.Context, decision.Id, decision.Revision, effect,
            proposal.PayloadDigest, proposal.ContextDigest, proposal.ApprovedAt!.Value);
        if (decision.Kind == ChatDecisionKind.ReviseTask)
        {
            try
            {
                await tasks.ApplyRevisionAsync(proposal.TaskRevision!, receipt, cancellationToken).ConfigureAwait(false);
                await UpdateAsync(claim, proposal, ChatDecisionState.Completed, "Task revision admitted.", CancellationToken.None)
                    .ConfigureAwait(false);
                var taskTarget = decision.Context.TaskId is { } tid ? $"&{tid}" : null;
                await AppendAsync(claim, decision.Context, Message("Harness", "Updated Task Definition.",
                        actionEvent: new(ChatEventKind.Success, "Updated Task Definition", taskTarget,
                            TargetContext: decision.Context,
                            Details: [new("Title", decision.Title),])),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException)
            {
                await UpdateAsync(claim, proposal, ChatDecisionState.Stale, "Task revision is stale or invalid. Prepare a new proposal.",
                    CancellationToken.None).ConfigureAwait(false);
            }

            return;
        }

        await PublishIssueAsync(claim, proposal, receipt, cancellationToken).ConfigureAwait(false);
    }

    private async Task PublishIssueAsync(IChatProjectClaim claim, ChatProposal proposal, OwnerApprovalReceipt receipt,
        CancellationToken cancellationToken)
    {
        var context = proposal.Decision.Context;
        try
        {
            var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
            var publicationClaim = await store.ClaimPublicationAsync(context.Project, cancellationToken, location.ProjectStateId,
                location.Checkout).ConfigureAwait(false);
            await using var publicationLifetime = publicationClaim.ConfigureAwait(false);
            if (proposal.Decision.State != ChatDecisionState.Reconcile
                && (context.TaskId is not null || context.PreparationId is not null))
            {
                var taskClaim = await taskStore.BeginUnitOfWorkAsync(location.ProjectStateId, context.Project, location.Checkout,
                    cancellationToken).ConfigureAwait(false);
                await using var lifetime = taskClaim.ConfigureAwait(false);
                await PublishWithScopeAsync(claim, proposal, receipt, ScopeFrom(context, taskClaim.Data), cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (proposal.Decision.State != ChatDecisionState.Reconcile && context.IssueId is { } issueId)
            {
                var issueClaim = await managedIssues.ClaimIssueAsync(context.Project, issueId, cancellationToken).ConfigureAwait(false);
                await using var lifetime = issueClaim.ConfigureAwait(false);
                var issue = issueClaim.Data.Issues.Single(item => item.Id == issueId);
                await PublishWithScopeAsync(claim, proposal, receipt, IssueScope(issue), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var scopeInput = string.IsNullOrWhiteSpace(proposal.TargetBranch)
                    ? ScopeInput.Empty
                    : new ScopeInput(proposal.TargetBranch, [], "");
                await PublishWithScopeAsync(claim, proposal, receipt, scopeInput, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (IssuePublicationRejectedException)
        {
            var publicationClaim = await store.ClaimPublicationAsync(context.Project, CancellationToken.None).ConfigureAwait(false);
            await using var publicationLifetime = publicationClaim.ConfigureAwait(false);
            await store.ResolvePublicationAsync(context.Project, proposal.OperationMarker!, CancellationToken.None).ConfigureAwait(false);
            await UpdateAsync(claim, proposal, ChatDecisionState.Failed, "The provider rejected publication. Review access and retry.",
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpectedFailure(exception) || exception is OperationCanceledException)
        {
            var stored = Current(claim.Data, context, proposal.Decision.Id, proposal.Decision.Revision);
            if (stored.Decision.State == ChatDecisionState.Completed)
            {
                return;
            }

            if (stored.Decision.State == ChatDecisionState.Reconcile)
            {
                await UpdateAsync(claim, stored, ChatDecisionState.Reconcile,
                    exception is PublicationHistoryException ? exception.Message
                        : "The publication outcome is uncertain. Retry reconciliation; no second write will be attempted.",
                    CancellationToken.None).ConfigureAwait(false);
                return;
            }

            var retryable = exception is ProviderReadException { Transient: true, } or IOException or HttpRequestException
                or TimeoutException or OperationCanceledException;
            var diagnostic = exception switch
            {
                PublicationHistoryException => exception.Message,
                _ when retryable => "The provider could not be reached before publication. Retry the approved operation.",
                _ => "Publication context could not be verified. Prepare a current proposal.",
            };
            await UpdateAsync(claim, stored, retryable ? ChatDecisionState.Failed : ChatDecisionState.Stale, diagnostic,
                CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task PublishWithScopeAsync(IChatProjectClaim claim, ChatProposal proposal, OwnerApprovalReceipt receipt,
        ScopeInput scope, CancellationToken cancellationToken)
    {
        var decision = proposal.Decision;
        await workspace.WithChatProjectAsync(decision.Context, scope.Branch, async (project, token, cancellation) =>
        {
            // Recovery uses only the exact operation marker. A coincidentally similar Issue cannot prove a send.
            if (decision.State == ChatDecisionState.Reconcile)
            {
                var exact = project.Issues.Where(issue => issue.Body?.Contains(proposal.OperationMarker!, StringComparison.Ordinal) == true)
                    .ToArray();
                if (exact.Length == 1 && exact[0].Title == proposal.IssueTitle && exact[0].Body == proposal.IssueBody)
                {
                    await workspace.CheckChatTextWhileAuthorityHeldAsync(decision.Context, IssueText(exact[0]), cancellation)
                        .ConfigureAwait(false);
                    await UpdateAsync(claim, proposal, ChatDecisionState.Completed, "Reconciled native publication.",
                            CancellationToken.None, exact[0])
                        .ConfigureAwait(false);
                    await store.ResolvePublicationAsync(decision.Context.Project, proposal.OperationMarker!, CancellationToken.None)
                        .ConfigureAwait(false);
                    return true;
                }

                await UpdateAsync(claim, proposal, ChatDecisionState.Reconcile,
                    "Publication outcome remains uncertain. Try reconciliation later.",
                    CancellationToken.None).ConfigureAwait(false);
                return false;
            }

            var current = Evidence(decision.Context, project, scope);
            if (decision.Destination != project.Destination || !receipt.Approves(decision.Context, AgentEffect.WriteRemoteIssueOrComment,
                IssuePublication.PayloadDigest(proposal.IssueTitle!, proposal.IssueBody!, proposal.IssueLabels, proposal.IssueMilestone),
                current.Digest))
            {
                throw new InvalidOperationException("The Issue proposal context changed.");
            }

            await workspace.CheckChatTextWhileAuthorityHeldAsync(decision.Context, proposal.IssueTitle + proposal.IssueBody, cancellation)
                .ConfigureAwait(false);

            if (project.Issues.Any(issue => issue.Body?.Contains(proposal.OperationMarker!, StringComparison.Ordinal) == true))
            {
                throw new InvalidOperationException("The operation marker already exists without a recorded send.");
            }

            var goal = IssuePublication.GoalMarker(proposal.Objective!);
            var duplicate = project.Issues.FirstOrDefault(issue => issue.Body?.Contains(goal, StringComparison.Ordinal) == true
                || string.Equals(issue.Title, proposal.IssueTitle, StringComparison.OrdinalIgnoreCase));
            if (duplicate is not null)
            {
                await workspace.CheckChatTextWhileAuthorityHeldAsync(decision.Context, IssueText(duplicate), cancellation)
                    .ConfigureAwait(false);
                await UpdateAsync(claim, proposal, ChatDecisionState.Completed, "Reused existing native Issue.", cancellation, duplicate)
                    .ConfigureAwait(false);
                return true;
            }

            var unresolved = claim.Data.Proposals.FirstOrDefault(item => item.Decision.State == ChatDecisionState.Reconcile
                && item.Decision.Kind == ChatDecisionKind.PublishIssue && item.OperationMarker != proposal.OperationMarker
                && (item.IssueBody?.Contains(goal, StringComparison.Ordinal) == true
                    || string.Equals(item.IssueTitle, proposal.IssueTitle, StringComparison.OrdinalIgnoreCase)))?.Decision.Id
                ?? await store.FindUnresolvedPublicationAsync(decision.Context.Project, goal, proposal.IssueTitle!,
                    proposal.OperationMarker!, cancellation).ConfigureAwait(false);
            if (unresolved is not null)
            {
                await UpdateAsync(claim, proposal, ChatDecisionState.Failed,
                    $"Publication {unresolved} is still uncertain. Reconcile that decision before retrying.", cancellation)
                    .ConfigureAwait(false);
                return false;
            }

            NativeMilestone? resolvedMilestone = null;
            if (!string.IsNullOrWhiteSpace(proposal.IssueMilestone))
            {
                resolvedMilestone = ResolveAvailableMilestones(decision.Context.Project).FirstOrDefault(item =>
                    string.Equals(item.Title.Trim(), proposal.IssueMilestone.Trim(), StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException(
                        $"The approved milestone '{proposal.IssueMilestone}' is no longer open or available.");
            }

            await UpdateAsync(claim, proposal, ChatDecisionState.Reconcile, "Publication intent recorded.", cancellation)
                .ConfigureAwait(false);
            await store.RecordPublicationAsync(decision.Context.Project,
                new PendingIssuePublication(decision.Id, goal, proposal.IssueTitle!, proposal.OperationMarker!,
                    decision.Context.WorkspaceId, project.Directory, proposal.PayloadDigest, proposal.ContextDigest, proposal.ApprovedAt),
                cancellation)
                .ConfigureAwait(false);
            var published = await publisher.PublishAsync(
                    receipt, proposal.IssueTitle!, proposal.IssueBody!, token, cancellation, proposal.IssueLabels, resolvedMilestone)
                .ConfigureAwait(false);
            if (published.Id <= 0 || published.Number <= 0 || !published.Url.IsAbsoluteUri
                || published.Title != proposal.IssueTitle || published.Body != proposal.IssueBody)
            {
                throw new InvalidDataException("The provider did not confirm the approved payload.");
            }

            await workspace.CheckChatTextWhileAuthorityHeldAsync(decision.Context, IssueText(published), CancellationToken.None)
                .ConfigureAwait(false);
            await UpdateAsync(claim, proposal, ChatDecisionState.Completed, "Published native Issue.",
                    CancellationToken.None, published)
                .ConfigureAwait(false);
            var actionEvent = new ChatActionEvent(ChatEventKind.Success, "Published Issue", $"#{published.Number}", published.Url,
                Details: [new("Title", published.Title),]);
            await AppendAsync(claim, decision.Context, Message("Harness", $"Published Issue #{published.Number}.",
                    actionEvent: actionEvent),
                CancellationToken.None).ConfigureAwait(false);
            await store.ResolvePublicationAsync(decision.Context.Project, proposal.OperationMarker!, CancellationToken.None)
                .ConfigureAwait(false);
            return true;
        }, cancellationToken, decision.State != ChatDecisionState.Reconcile,
            discussionIssueId: scope.Discussion?.Source.IssueId).ConfigureAwait(false);
    }

    private static string IssueText(NativeIssue issue)
    {
        return JsonSerializer.Serialize(new[] { issue, }, ChatJsonContext.Default.NativeIssueArray);
    }
}