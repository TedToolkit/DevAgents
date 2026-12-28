// -----------------------------------------------------------------------
// <copyright file="ChatService.IssueAuthoring.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Agents.Chat;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
    private async Task PrepareIssueAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatMessage owner,
        ChatProposal? prior,
        CancellationToken cancellationToken)
    {
        if (context.Project.Provider is not (RepositoryPlatform.GitHub or RepositoryPlatform.GitLab))
        {
            throw new InvalidOperationException(
                "Native Issue publication currently requires a supported GitHub or GitLab Project.");
        }

        var scope = await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var evidence = await CaptureAsync(context, scope, cancellationToken, ProjectContextRole.IssueAuthor)
            .ConfigureAwait(false);
        var visibleMessages = claim.Data.Conversation(context);
        var objective = ResolveIssueAuthoringObjective(visibleMessages, owner, prior);
        var goalMarker = IssuePublication.GoalMarker(objective);
        var duplicate = evidence.Project.Issues.FirstOrDefault(issue =>
            issue.Body?.Contains(goalMarker, StringComparison.Ordinal) == true);
        if (duplicate is not null)
        {
            var reuseId = prior?.Decision.Id ?? Guid.NewGuid();
            var reuseRevision = (prior?.Decision.Revision ?? 0) + 1;
            await AddReuseAsync(
                    claim, context, evidence, objective, reuseId, reuseRevision, owner.Id, prior, duplicate, null,
                    cancellationToken)
                .ConfigureAwait(false);
            await AppendAsync(
                    claim,
                    context,
                    Message(
                        "Harness",
                        "An existing native Issue matches the objective.",
                        actionEvent: new(
                            ChatEventKind.Info,
                            "Matched existing Issue",
                            $"#{duplicate.Number}",
                            duplicate.Url,
                            Details: [new("Title", duplicate.Title),]),
                        modeId: owner.ModeId),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var priorText = prior is null ? null : $"{prior.IssueTitle}\n\n{prior.IssueBody}";
        var direction = prior is null ? objective : $"{objective}\nRevision guidance: {owner.Text}";
        var references = await ReferenceContextAsync(context, owner.Text, cancellationToken).ConfigureAwait(false);
        var history = RecentHistory(claim, context);
        var outputLanguage = ResolveChatLanguage();
        var allowClarification = prior is null && owner.ModeId is ChatModeId.DraftIssue or ChatModeId.FollowUpIssue;

        await workspace.CheckChatTextAsync(context, evidence.Text + "\n" + references + "\n" + history, cancellationToken)
            .ConfigureAwait(false);
        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);

        var roleAssignment = ResolveIssueAuthorAssignment(context.Project);
        var resumeSession = ResolveResumeSession(visibleMessages);
        var persistedSessions = AgentSessionRef.FromMessages(visibleMessages, evidence.Project.Directory).ToHashSet();
        var objectKind = "Project";
        if (context.TaskId is not null)
        {
            objectKind = "Task";
        }
        else if (context.IssueId is not null)
        {
            objectKind = "Issue";
        }

        var diagnosticContext = new AgentDiagnosticContext(
            Source: "Chat",
            ProjectName: context.Project.ToString(),
            ObjectKind: objectKind,
            ObjectId: context.TaskId ?? context.IssueId,
            Stage: "IssueAuthoring",
            Role: nameof(AgentRole.IssueAuthor));

        var (turn, run) = await issueAuthor.ClarifyOrAuthorAsync(
                evidence.Project,
                context.Project.Provider,
                evidence.Text,
                references,
                history,
                direction,
                priorText,
                outputLanguage,
                allowClarification,
                roleAssignment,
                resumeSession,
                evidence.Project.Directory,
                diagnosticContext,
                cancellationToken)
            .ConfigureAwait(false);

        var persisted = false;
        try
        {
            if (turn.ShouldClarify)
            {
                await workspace.CheckChatTextAsync(context, turn.Reply, cancellationToken).ConfigureAwait(false);
                await AppendAsync(
                        claim,
                        context,
                        Message(
                            "Issue Author",
                            turn.Reply,
                            run.RunId,
                            turn.Questions,
                            modeId: owner.ModeId,
                            runtime: run.Runtime,
                            modelId: run.ModelId,
                            reasoningEffort: run.ReasoningEffort,
                            tokenUsage: run.TokenUsage,
                            sessionId: run.SessionId,
                            profileDirectory: run.ProfileDirectory),
                        cancellationToken)
                    .ConfigureAwait(false);
                persisted = true;

                await AgentActivityPublisher.TryPublishAsync(
                        activity,
                        AgentActivityRole.Architect,
                        AgentActivityEventKind.ChatReplyReceived,
                        AgentActivityAttention.Informational,
                        CreateChatTarget(context, openChat: true),
                        time,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                return;
            }

            var draft = turn.Draft ?? throw new InvalidDataException("The Issue author returned no proposal.");
            await MaterializeIssueProposalsAsync(
                    claim,
                    context,
                    owner,
                    evidence,
                    scope,
                    [new IssueMaterializationItem(objective, draft, prior, TargetBranch: null),],
                    run,
                    owner.ModeId,
                    summaryMessage: null,
                    verifyStrictExistingIssue: true,
                    cancellationToken)
                .ConfigureAwait(false);
            persisted = true;
        }
        finally
        {
            if (!persisted)
            {
                await ArchiveIfUnpersistedAsync(run, persistedSessions, evidence.Project.Directory)
                    .ConfigureAwait(false);
            }
        }
    }

    private async Task MaterializeIssueProposalsAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatMessage owner,
        CapturedEvidence evidence,
        ScopeInput scope,
        IReadOnlyList<IssueMaterializationItem> items,
        AgentRunResult run,
        ChatModeId? modeId,
        string? summaryMessage,
        bool verifyStrictExistingIssue,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(run.FinalResponse))
        {
            await workspace.CheckChatTextAsync(context, run.FinalResponse, cancellationToken).ConfigureAwait(false);
        }

        foreach (var item in items)
        {
            await workspace.CheckChatTextAsync(context, item.Draft.Title + "\n" + item.Draft.Body, cancellationToken)
                .ConfigureAwait(false);
        }

        var current = await CaptureAsync(context, scope, cancellationToken, ProjectContextRole.IssueAuthor)
            .ConfigureAwait(false);
        if (current.Digest != evidence.Digest)
        {
            throw new InvalidOperationException("The Issue authoring context changed. Retry the request.");
        }

        var createdCount = 0;
        var reusedCount = 0;
        foreach (var item in items)
        {
            var id = item.Prior?.Decision.Id ?? Guid.NewGuid();
            var revision = (item.Prior?.Decision.Revision ?? 0) + 1;
            var goalMarker = IssuePublication.GoalMarker(item.Objective);

            var duplicate = current.Project.Issues.FirstOrDefault(issue =>
                issue.Body?.Contains(goalMarker, StringComparison.Ordinal) == true);

            if (duplicate is null && item.Draft.ExistingIssueNumber is { } existingNum)
            {
                if (verifyStrictExistingIssue)
                {
                    var observed = evidence.Project.Issues.SingleOrDefault(issue => issue.Number == existingNum);
                    var matched = current.Project.Issues.SingleOrDefault(issue => issue.Number == existingNum);
                    if (observed is null || matched is null || observed.Id != matched.Id
                        || IssueIntake.Revision(observed, context.Project.RepositoryId)
                            != IssueIntake.Revision(matched, context.Project.RepositoryId))
                    {
                        throw new InvalidDataException("The suggested existing Issue is unverified.");
                    }

                    duplicate = matched;
                }
                else
                {
                    duplicate = current.Project.Issues.SingleOrDefault(issue => issue.Number == existingNum);
                }
            }

            if (duplicate is not null)
            {
                await AddReuseAsync(
                        claim, context, current, item.Objective, id, revision, owner.Id, item.Prior, duplicate,
                        run.RunId, cancellationToken)
                    .ConfigureAwait(false);
                reusedCount++;
                continue;
            }

            var title = item.Draft.Title.Trim();
            var operation = IssuePublication.OperationMarker(id, revision);
            var body = $"{item.Draft.Body.Trim()}\n\n{goalMarker}\n{operation}";
            var decision = new ChatDecision(
                id,
                revision,
                context,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Pending,
                title,
                body,
                Destination: current.Project.Destination);
            var proposal = new ChatProposal(
                decision,
                IssuePublication.PayloadDigest(title, body),
                current.Digest,
                owner.Id,
                item.Objective,
                operation,
                title,
                body,
                RunId: run.RunId,
                TargetBranch: item.TargetBranch);
            await AddProposalAsync(claim, proposal, item.Prior, cancellationToken).ConfigureAwait(false);
            await PublishPendingProposalAsync(context, decision, AgentActivityRole.Architect, cancellationToken)
                .ConfigureAwait(false);
            createdCount++;
        }

        var messageText = summaryMessage;
        if (string.IsNullOrWhiteSpace(messageText))
        {
            messageText = createdCount == 0 && reusedCount > 0
                ? "An existing Issue covers the objective."
                : "The Issue draft is ready for owner review.";
        }

        await AppendAsync(
                claim,
                context,
                Message(
                    "Issue Author",
                    messageText,
                    run.RunId,
                    modeId: modeId,
                    runtime: run.Runtime,
                    modelId: run.ModelId,
                    reasoningEffort: run.ReasoningEffort,
                    tokenUsage: run.TokenUsage,
                    sessionId: run.SessionId,
                    profileDirectory: run.ProfileDirectory),
                cancellationToken)
            .ConfigureAwait(false);
    }

    private AgentRoleAssignment? ResolveIssueAuthorAssignment(RepositoryIdentity project)
    {
        return workspace.ResolveEffectiveAgentAssignment(project, AgentRole.IssueAuthor)
            ?? workspace.ResolveEffectiveAgentAssignment(project, AgentRole.Chat);
    }

    private static string ResolveIssueAuthoringObjective(
        IReadOnlyList<ChatMessage> visibleMessages,
        ChatMessage owner,
        ChatProposal? prior)
    {
        if (prior?.Objective is { } existingObjective && !string.IsNullOrWhiteSpace(existingObjective))
        {
            return existingObjective;
        }

        if (owner.ModeId is not (ChatModeId.DraftIssue or ChatModeId.FollowUpIssue))
        {
            return owner.Text;
        }

        // Walk backward through an active clarification chain for this mode so the goal marker
        // hashes the owner's original objective rather than the Q&A answer payload.
        var lastBeforeOwner = visibleMessages.Count - 1;
        while (lastBeforeOwner >= 0 && visibleMessages[lastBeforeOwner].Id != owner.Id)
        {
            lastBeforeOwner--;
        }

        var index = lastBeforeOwner - 1;
        string? candidateObjective = null;
        while (index >= 0)
        {
            var msg = visibleMessages[index];
            if (msg.ModeId != owner.ModeId)
            {
                break;
            }

            if (string.Equals(msg.Author, "Owner", StringComparison.Ordinal))
            {
                candidateObjective = msg.Text;
            }
            else if (string.Equals(msg.Author, "Issue Author", StringComparison.Ordinal)
                && (msg.Questions is null || msg.Questions.Count == 0))
            {
                break;
            }

            index--;
        }

        return string.IsNullOrWhiteSpace(candidateObjective) ? owner.Text : candidateObjective;
    }

    private sealed record IssueMaterializationItem(
        string Objective,
        ParsedIssueDraft Draft,
        ChatProposal? Prior,
        string? TargetBranch);
}