// -----------------------------------------------------------------------
// <copyright file="ChatService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Chat;

[Singleton<IChatService>]
internal sealed partial class ChatService(WorkspaceService workspace, IChatProjectStore store, ITaskRepository taskStore,
    TaskPreparationService tasks, IAgentExecutionGateway agents, IssueWorkflow issueAuthor, IGitHubIssuePublisher publisher,
    TimeProvider time, ManagedIssueService managedIssues, IProjectObjectResolver resolver, TaskPreviewStore? taskPreviews = null,
    IAgentActivityService? activity = null, IAppearanceService? appearance = null)
    : IChatService
{
    private readonly ConcurrentDictionary<(string Root, Guid ProjectStateId, RepositoryIdentity Identity),
        IReadOnlyList<ActiveChatSessionSummary>> _activeSessionCache = [];

    public async Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var projects = RequireContext(context).Projects;
        var projectReads = await Task.WhenAll(projects.Select(async project =>
            (project.Identity, Data: await ReadProjectAsync(project.Identity, cancellationToken).ConfigureAwait(false))))
            .ConfigureAwait(false);
        var data = projectReads.FirstOrDefault(item => item.Identity == context.Project).Data
            ?? ChatProjectData.Empty(context.WorkspaceId, context.Project);
        var pending = projectReads
            .SelectMany(item => item.Data.Proposals)
            .Select(proposal => proposal.Decision)
            .Where(decision => decision.RequiresAttention())
            .ToArray();

        RequireContext(context);
        var messages = data.Conversation(context);
        var visibleMessageIds = messages.Select(item => item.Id).ToHashSet();
        return new(context, messages,
            data.Proposals.Where(item => item.Decision.Context == context
                && (visibleMessageIds.Contains(item.SourceMessageId) || item.Decision.RequiresAttention()))
                .Select(item => item.Decision).ToArray(),
            pending, agents.InteractiveBusy);
    }

    public async Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        RequireContext(context);
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            RequireContext(context);
            var cleared = claim.Data.ClearConversation(context);
            if (!ReferenceEquals(cleared, claim.Data))
            {
                await claim.WriteAsync(cleared, cancellationToken).ConfigureAwait(false);
                InvalidateActiveSessionCache(context.Project);
            }
        }

        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
    {
        var state = workspace.State;
        if (string.IsNullOrWhiteSpace(state.Root) || state.Projects.Count == 0)
        {
            return [];
        }

        var root = state.Root;
        foreach (var key in _activeSessionCache.Keys.ToArray())
        {
            if (!WorkspacePaths.SamePath(key.Root, root))
            {
                _activeSessionCache.TryRemove(key, out _);
            }
        }

        var perProject = await Task.WhenAll(state.Projects.Select(async observation =>
        {
            var identity = observation.Registration.Identity;
            var cacheKey = (root, observation.Registration.ProjectStateId, identity);
            if (_activeSessionCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            var name = string.IsNullOrWhiteSpace(observation.Registration.LastKnownFullName)
                ? $"{identity.Provider} #{identity.RepositoryId}"
                : observation.Registration.LastKnownFullName;
            try
            {
                var data = await ReadProjectAsync(identity, cancellationToken).ConfigureAwait(false);
                var built = BuildProjectSessionSummaries(name, data);
                _activeSessionCache[cacheKey] = built;
                return built;
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException
                or InvalidOperationException or UnauthorizedAccessException or JsonException)
            {
                return Array.Empty<ActiveChatSessionSummary>();
            }
        })).ConfigureAwait(false);

        return perProject
            .SelectMany(items => items)
            .OrderByDescending(item => item.PendingDecisionCount > 0)
            .ThenByDescending(item => item.LastMessageAt)
            .Take(20)
            .ToArray();
    }

    private void InvalidateActiveSessionCache(RepositoryIdentity project)
    {
        foreach (var key in _activeSessionCache.Keys.ToArray())
        {
            if (key.Identity == project)
            {
                _activeSessionCache.TryRemove(key, out _);
            }
        }
    }

    private static List<ActiveChatSessionSummary> BuildProjectSessionSummaries(string projectName, ChatProjectData data)
    {
        var summaries = new List<ActiveChatSessionSummary>();
        var contexts = data.Messages.Select(item => item.Context)
            .Concat(data.Proposals.Select(item => item.Decision.Context))
            .Distinct();
        foreach (var context in contexts)
        {
            var conversation = data.Conversation(context);
            var pendingCount = data.Proposals.Count(item =>
                item.Decision.Context == context && item.Decision.RequiresAttention());
            if (conversation.Count == 0 && pendingCount == 0)
            {
                continue;
            }

            var lastMessage = conversation.Count > 0 ? conversation[^1] : null;
            var lastAt = lastMessage?.At ?? DateTimeOffset.MinValue;
            var lastAuthor = lastMessage?.Author ?? "";
            var preview = FormatSessionPreview(lastMessage?.Text);
            summaries.Add(new ActiveChatSessionSummary(
                context,
                projectName,
                lastAt,
                lastAuthor,
                preview,
                conversation.Count,
                pendingCount));
        }

        return summaries;
    }

    private static string FormatSessionPreview(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var singleLine = string.Join(" ", text.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return singleLine.Length > 80 ? singleLine[..77] + "..." : singleLine;
    }

    public async Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        if (!Enum.IsDefined(intent))
        {
            throw new ArgumentException("Unknown Chat intent.", nameof(intent));
        }

        if (intent == ChatIntent.PrepareIssue && context.Project.Provider != RepositoryPlatform.GitHub)
        {
            throw new InvalidOperationException("Chat Issue publication currently supports GitHub Projects.");
        }

        if (context.PreparationId is not null)
        {
            await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        }

        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var prior = intent == ChatIntent.ReviseProposal
                ? Current(claim.Data, context, proposalId ?? Guid.Empty, expectedRevision ?? 0)
                : null;
            if (prior is not null && prior.Decision.State != ChatDecisionState.Pending)
            {
                throw new InvalidOperationException("Only a current pending decision can be revised.");
            }

            await workspace.CheckChatTextAsync(context, text, cancellationToken).ConfigureAwait(false);
            var owner = Message("Owner", text);
            await AppendAsync(claim, context, owner, cancellationToken).ConfigureAwait(false);
            try
            {
                await ProcessAsync(claim, context, owner, intent, prior, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await AppendAsync(claim, context, Message("Harness", "The Chat operation was interrupted. Retry the request.",
                        actionEvent: new(ChatEventKind.Warning, "Response stopped")),
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                await AppendAsync(claim, context,
                    Message("Harness", "The Chat operation could not complete. Check the current Project and runtime.",
                        actionEvent: new(ChatEventKind.Failure, "Chat operation failed")),
                    CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException("The Chat operation could not complete. Check the current Project and runtime.");
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
        CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var proposal = Current(claim.Data, context, proposalId, revision);
            if (proposal.Decision.State != ChatDecisionState.Pending)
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
                    Decision = proposal.Decision with { State = ChatDecisionState.Approved, },
                };
                await ReplaceAsync(claim, proposal, cancellationToken).ConfigureAwait(false);
                await ExecuteApprovedAsync(claim, proposal, cancellationToken).ConfigureAwait(false);
                await PublishDecisionOutcomeAsync(context, proposal, true, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await UpdateAsync(claim, proposal, ChatDecisionState.Rejected, "Rejected by owner.", cancellationToken)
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

    private async Task ProcessAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner, ChatIntent intent,
        ChatProposal? prior, CancellationToken cancellationToken)
    {
        switch (intent)
        {
            case ChatIntent.PrepareIssue:
            case ChatIntent.ReviseProposal when prior?.Decision.Kind == ChatDecisionKind.PublishIssue:
                await PrepareIssueAsync(claim, context, owner, prior, cancellationToken).ConfigureAwait(false);
                break;

            case ChatIntent.ReviseTask:
            case ChatIntent.ReviseProposal:
                await PrepareTaskAsync(claim, context, owner, prior, cancellationToken).ConfigureAwait(false);
                break;

            case ChatIntent.ClarifyPreparation:
                var preparation = await tasks.ClarifyAsync(context, owner.Id, owner.Text, cancellationToken).ConfigureAwait(false);
                await AppendAsync(claim, context, Message("Harness", $"Preparation {preparation.Status}. {preparation.Diagnostic}"
                    + string.Join("\n", preparation.Questions.Select(item => item.Question))), cancellationToken).ConfigureAwait(false);
                break;

            case ChatIntent.AnalyzeIssueDefinition:
                await AnalyzeIssueDefinitionAsync(claim, context, owner, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await DiscussAsync(claim, context, owner.Text, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private async Task AnalyzeIssueDefinitionAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner,
        CancellationToken cancellationToken)
    {
        if (context.IssueId is not { } issueId)
        {
            throw new InvalidOperationException("Select a managed Issue before requesting analysis.");
        }

        var issue = await managedIssues.AnalyzeAsync(context.Project, issueId, owner.Text, cancellationToken).ConfigureAwait(false);
        var definition = issue.Current;
        var summary = definition is null
            ? $"{issue.Reference} analysis {issue.AnalysisState}. {issue.Diagnostic}"
            : $"{issue.Reference} Issue Definition revision {definition.Version}. {issue.AnalysisState}.\n"
                + definition.Objective + "\n" + string.Join('\n', definition.OpenQuestions);
        await workspace.CheckChatTextAsync(context, summary, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Issue Analyst", summary, definition?.Provenance.RunId), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task DiscussAsync(IChatProjectClaim claim, ChatContext context, string ownerText, CancellationToken cancellationToken)
    {
        var scope = await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var evidence = scope.Sources.Count == 0 && scope.Discussion is null
            ? await CaptureLocalAsync(context, scope, cancellationToken).ConfigureAwait(false)
            : await CaptureAsync(context, scope, cancellationToken).ConfigureAwait(false);
        var history = RecentHistory(claim, context);
        var references = await ReferenceContextAsync(context, ownerText, cancellationToken).ConfigureAwait(false);
        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var outputLanguage = ResolveChatLanguage();
        var prompt = ChatPromptBuilder.BuildProjectPrompt(context, evidence.Text, references, history, outputLanguage);
        await workspace.CheckChatTextAsync(context, prompt, cancellationToken).ConfigureAwait(false);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Chat);
        var result = await agents.AnalyzeAsync(evidence.Project.Directory, prompt, null,
            ChatReplySchema.CreateSchema(), null, cancellationToken,
            usesInteractiveSlot: true, roleAssignment: roleAssignment).ConfigureAwait(false);
        var response = result.FinalResponse;
        if (result.Status != AgentRunStatus.Completed || result.IsPartial || string.IsNullOrWhiteSpace(response))
        {
            throw new InvalidOperationException("The interactive runtime did not return a complete response.");
        }

        var (replyText, questions) = ChatReplyParser.Parse(response);
        await workspace.CheckChatTextAsync(context, replyText, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Agent", replyText, result.RunId, questions), cancellationToken).ConfigureAwait(false);
        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.Architect,
            AgentActivityEventKind.ChatReplyReceived,
            AgentActivityAttention.Informational,
            CreateChatTarget(context, openChat: true),
            time,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task PrepareIssueAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner, ChatProposal? prior,
        CancellationToken cancellationToken)
    {
        if (context.Project.Provider != RepositoryPlatform.GitHub)
        {
            throw new InvalidOperationException(
                "Native Issue publication currently requires a GitHub Project. Issue analysis remains available.");
        }

        var scope = await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var evidence = await CaptureAsync(context, scope, cancellationToken).ConfigureAwait(false);
        var objective = prior?.Objective ?? owner.Text;
        var id = prior?.Decision.Id ?? Guid.NewGuid();
        var revision = (prior?.Decision.Revision ?? 0) + 1;
        var goalMarker = IssuePublication.GoalMarker(objective);
        var duplicate = evidence.Project.Issues.FirstOrDefault(issue => issue.Body?.Contains(goalMarker, StringComparison.Ordinal) == true);
        if (duplicate is not null)
        {
            await AddReuseAsync(claim, context, evidence, objective, id, revision, owner.Id, prior, duplicate, null, cancellationToken)
                .ConfigureAwait(false);
            await AppendAsync(claim, context, Message("Harness", "An existing native Issue matches the objective.",
                    actionEvent: new(ChatEventKind.Info, "Matched existing Issue", $"#{duplicate.Number}", duplicate.Url,
                        Details: [new("Title", duplicate.Title),])),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var priorText = prior is null ? null : $"{prior.IssueTitle}\n\n{prior.IssueBody}";
        var direction = prior is null ? objective : $"{objective}\nRevision guidance: {owner.Text}";
        var references = await ReferenceContextAsync(context, owner.Text, cancellationToken).ConfigureAwait(false);
        var authorContext = $"{evidence.Text}\nResolved Project objects:\n{references}\n"
            + $"Recent conversation:\n{RecentHistory(claim, context)}";
        await workspace.CheckChatTextAsync(context, authorContext, cancellationToken).ConfigureAwait(false);
        var (draft, run) = await issueAuthor.AuthorAsync(evidence.Project, authorContext, direction, priorText, cancellationToken)
            .ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, run.FinalResponse!, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, draft.Title + draft.Body, cancellationToken).ConfigureAwait(false);
        var current = await CaptureAsync(context, await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false), cancellationToken)
            .ConfigureAwait(false);
        if (current.Digest != evidence.Digest)
        {
            throw new InvalidOperationException("The Issue authoring context changed. Retry the request.");
        }

        if (draft.ExistingIssueNumber is { } number)
        {
            var observed = evidence.Project.Issues.SingleOrDefault(issue => issue.Number == number);
            duplicate = current.Project.Issues.SingleOrDefault(issue => issue.Number == number);
            if (observed is null || duplicate is null || observed.Id != duplicate.Id
                || IssueIntake.Revision(observed, context.Project.RepositoryId)
                    != IssueIntake.Revision(duplicate, context.Project.RepositoryId))
            {
                throw new InvalidDataException("The suggested existing Issue is unverified.");
            }

            await AddReuseAsync(claim, context, current, objective, id, revision, owner.Id, prior, duplicate, run.RunId,
                    cancellationToken)
                .ConfigureAwait(false);
            await AppendAsync(claim, context, Message("Issue Author", "An existing Issue covers the objective.", run.RunId),
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var title = draft.Title.Trim();
        var operation = IssuePublication.OperationMarker(id, revision);
        var body = $"{draft.Body.Trim()}\n\n{goalMarker}\n{operation}";
        var decision = new ChatDecision(id, revision, context, ChatDecisionKind.PublishIssue, ChatDecisionState.Pending,
            title, body, Destination: current.Project.Destination);
        var proposal = new ChatProposal(decision, IssuePublication.PayloadDigest(title, body), current.Digest, owner.Id, objective,
            operation, title, body, RunId: run.RunId);
        await AddProposalAsync(claim, proposal, prior, cancellationToken).ConfigureAwait(false);
        await PublishPendingProposalAsync(context, decision, AgentActivityRole.Architect, cancellationToken)
            .ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Issue Author", "The Issue draft is ready for owner review.", run.RunId),
                cancellationToken)
            .ConfigureAwait(false);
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

    private async Task PrepareTaskAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner, ChatProposal? prior,
        CancellationToken cancellationToken)
    {
        var direction = prior is null ? owner.Text : $"Previous draft:\n{prior.Decision.Markdown}\nRevision guidance:\n{owner.Text}";
        var guidance = $"Recent conversation:\n{RecentHistory(claim, context)}\nRequested revision:\n{direction}";
        await workspace.CheckChatTextAsync(context, guidance, cancellationToken).ConfigureAwait(false);
        var draft = await tasks.ProposeRevisionAsync(context, guidance, cancellationToken).ConfigureAwait(false);
        var definition = draft.Definition;
        var markdown = TaskRevisionPreview.Markdown(definition);
        await workspace.CheckChatTextAsync(context, markdown, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, JsonSerializer.Serialize(draft, ChatJsonContext.Default.TaskRevisionDraft),
            cancellationToken).ConfigureAwait(false);
        var decision = new ChatDecision(prior?.Decision.Id ?? Guid.NewGuid(), (prior?.Decision.Revision ?? 0) + 1, context,
            ChatDecisionKind.ReviseTask, ChatDecisionState.Pending, definition.Title, markdown);
        await AddProposalAsync(claim, new ChatProposal(decision, draft.PayloadDigest, draft.ContextDigest, owner.Id,
                TaskRevision: draft, RunId: draft.Attempt.RunId),
            prior, cancellationToken).ConfigureAwait(false);
        await PublishPendingProposalAsync(context, decision, AgentActivityRole.Planner, cancellationToken)
            .ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Planner", "The revised Task definition is ready for owner review.", draft.Attempt.RunId),
            cancellationToken).ConfigureAwait(false);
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
                await PublishWithScopeAsync(claim, proposal, receipt, ScopeInput.Empty, cancellationToken).ConfigureAwait(false);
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
                IssuePublication.PayloadDigest(proposal.IssueTitle!, proposal.IssueBody!), current.Digest))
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

            await UpdateAsync(claim, proposal, ChatDecisionState.Reconcile, "Publication intent recorded.", cancellation)
                .ConfigureAwait(false);
            await store.RecordPublicationAsync(decision.Context.Project,
                new PendingIssuePublication(decision.Id, goal, proposal.IssueTitle!, proposal.OperationMarker!,
                    decision.Context.WorkspaceId, project.Directory, proposal.PayloadDigest, proposal.ContextDigest, proposal.ApprovedAt),
                cancellation)
                .ConfigureAwait(false);
            var published = await publisher.PublishAsync(receipt, proposal.IssueTitle!, proposal.IssueBody!, token, cancellation)
                .ConfigureAwait(false);
            if (published.Id <= 0 || published.Number <= 0 || !published.Url.IsAbsoluteUri
                || published.Title != proposal.IssueTitle || published.Body != proposal.IssueBody)
            {
                throw new InvalidDataException("The provider did not confirm the approved payload.");
            }

            await workspace.CheckChatTextWhileAuthorityHeldAsync(decision.Context, IssueText(published), CancellationToken.None)
                .ConfigureAwait(false);
            await UpdateAsync(claim, proposal, ChatDecisionState.Completed, "Published native Issue.", CancellationToken.None, published)
                .ConfigureAwait(false);
            await AppendAsync(claim, decision.Context, Message("Harness", $"Published Issue #{published.Number}.",
                    actionEvent: new(ChatEventKind.Success, "Published Issue", $"#{published.Number}", published.Url,
                        Details: [new("Title", published.Title),])),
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

    private async Task<CapturedEvidence> CaptureLocalAsync(ChatContext context, ScopeInput scope, CancellationToken cancellationToken)
    {
        var result = await workspace.WithLocalChatProjectAsync(context, scope.Branch, (project, _) =>
            Task.FromResult(Evidence(context, project, scope)), cancellationToken).ConfigureAwait(false);
        var issueTitles = string.Join("\n", result.Project.Issues.Select(issue => issue.Title));
        await workspace.CheckChatTextAsync(context, result.Text + issueTitles, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<CapturedEvidence> CaptureAsync(ChatContext context, ScopeInput scope, CancellationToken cancellationToken)
    {
        var result = await workspace.WithChatProjectAsync(context, scope.Branch, (project, _, _) =>
            Task.FromResult(Evidence(context, project, scope)), cancellationToken,
            discussionIssueId: scope.Discussion?.Source.IssueId).ConfigureAwait(false);
        var issueTitles = string.Join("\n", result.Project.Issues.Select(issue => issue.Title));
        await workspace.CheckChatTextAsync(context, result.Text + issueTitles, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static CapturedEvidence Evidence(ChatContext context, ChatProjectContext project, ScopeInput scope)
    {
        if (scope.Discussion is { IsAvailable: true, } discussion
            && (project.Discussion is not { IsAvailable: true, } current || current.Source != discussion.Source
                || current.Digest != discussion.Digest))
        {
            throw new InvalidOperationException("The referenced native Issue discussion changed.");
        }

        var sources = scope.Sources.OrderBy(item => item.IssueId).Select(reference => project.Issues.SingleOrDefault(issue =>
                issue.Id == reference.IssueId && IssueIntake.Revision(issue, context.Project.RepositoryId) == reference.Revision)
            ?? throw new InvalidOperationException("The referenced native Issue changed.")).ToArray();
        var sourceJson = JsonSerializer.Serialize(sources, ChatJsonContext.Default.NativeIssueArray);
        var guidanceEntries = project.Guidance.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        var guidance = project.Setup is { RevisionAvailable: true, } setup
            ? Projects.ProjectContextMapBuilder.BuildPromptContext(setup, Projects.ProjectContextRole.Chat)
            : string.Join("\n", guidanceEntries.Select(item => $"{item.Key}:\n{item.Value}"));
        var digestInputs = project.Setup is { RevisionAvailable: true, } activeSetup
            ? new[]
                {
                    project.AuthorityDigest,
                    project.Destination,
                    project.Branch,
                    scope.Text,
                    activeSetup.ContextDigest,
                }
                .Concat(scope.Sources.OrderBy(item => item.IssueId).SelectMany(item =>
                    new[] { item.IssueId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Revision, }))
                .ToArray()
            : new[]
                {
                    project.AuthorityDigest,
                    project.Destination,
                    project.Branch,
                    scope.Text,
                }
                .Concat(scope.Sources.OrderBy(item => item.IssueId).SelectMany(item =>
                    new[] { item.IssueId.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Revision, }))
                .Concat(guidanceEntries.SelectMany(item => new[] { item.Key, item.Value, })).ToArray();
        var digest = ChatProjectData.Digest(JsonSerializer.Serialize(digestInputs, ChatJsonContext.Default.StringArray));
        return new(project, $"Destination: {project.Destination}\nTarget: {project.Branch}\n{scope.Text}\n{sourceJson}\n{guidance}",
            digest);
    }

    private async Task<ScopeInput> ReadScopeAsync(ChatContext context, CancellationToken cancellationToken)
    {
        if (context.IssueId is { } issueId)
        {
            var issue = await managedIssues.ReadDetailAsync(context.Project, issueId, cancellationToken).ConfigureAwait(false);
            return IssueScope(issue);
        }

        if (context.ReviewId is { } reviewId)
        {
            var reviews = await managedIssues.ReadReviewsAsync(context.Project, cancellationToken).ConfigureAwait(false);
            var review = reviews.SingleOrDefault(item => item.Id == reviewId)
                ?? throw new InvalidOperationException("The selected Review no longer exists.");
            return new(null, [], JsonSerializer.Serialize(review, ChatJsonContext.Default.ManagedReview));
        }

        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        if (context.TaskId is not null || context.PreparationId is not null)
        {
            var data = await taskStore.ReadAsync(location.ProjectStateId, context.Project, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
            return ScopeFrom(context, data);
        }

        return await ReadTabSummaryScopeAsync(context, (location.ProjectStateId, location.Checkout), cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<ScopeInput> ReadTabSummaryScopeAsync(ChatContext context, (Guid ProjectStateId, string Checkout) location,
        CancellationToken cancellationToken)
    {
        switch (context.Tab)
        {
            case ChatTabKind.Tasks:
                var taskData = await taskStore.ReadAsync(location.ProjectStateId, context.Project, location.Checkout, cancellationToken)
                    .ConfigureAwait(false);
                var taskSummary = string.Join('\n', taskData.Tasks.Take(20)
                    .Select(item => $"{item.Reference} {item.Current.Title} (branch: {item.Current.TargetBranch})"));
                return new(null, [], string.IsNullOrWhiteSpace(taskSummary) ? "No tasks in this Project yet." : taskSummary);

            case ChatTabKind.Reviews:
                var reviews = await managedIssues.ReadReviewsAsync(context.Project, cancellationToken).ConfigureAwait(false);
                var reviewSummary = string.Join('\n', reviews.Take(20)
                    .Select(item => $"{item.Reference} (PR/MR #{item.NativeNumber}) {item.NativeUrl}"));
                return new(null, [], string.IsNullOrWhiteSpace(reviewSummary) ? "No reviews in this Project yet." : reviewSummary);

            case ChatTabKind.Settings:
                var settings = await workspace.ReadScopeSettingsAsync(
                    new WorkspaceSettingsScope(workspace.State.Root, ProjectIdentity: context.Project),
                    cancellationToken).ConfigureAwait(false);
                return new(null, [],
                    $"Effective settings: {JsonSerializer.Serialize(settings.Effective, ChatJsonContext.Default.WorkspaceScopeOverrides)}\n"
                    + $"Overrides: {JsonSerializer.Serialize(settings.Overrides, ChatJsonContext.Default.WorkspaceScopeOverrides)}");

            default:
                return ScopeInput.Empty;
        }
    }

    private static ScopeInput IssueScope(ManagedIssue issue)
    {
        var definition = issue.Current is { } current
            ? JsonSerializer.Serialize(current, ChatJsonContext.Default.IssueDefinition) : issue.Source.Issue.Title;
        var discussion = issue.Discussion is { } observed
            ? JsonSerializer.Serialize(observed, ChatJsonContext.Default.NativeIssueDiscussion) : "";
        return new(null, [issue.Source.Reference,], definition + "\n" + discussion, issue.Discussion);
    }

    private async Task<string> ReferenceContextAsync(ChatContext scope, string text, CancellationToken cancellationToken)
    {
        var results = new List<string>();
        foreach (var reference in ObjectReferences().Matches(text).Select(item => item.Value).Distinct(StringComparer.Ordinal))
        {
            try
            {
                var result = await resolver.ResolveAsync(reference, scope.Project, cancellationToken).ConfigureAwait(false);
                results.Add($"{reference} = {result.ProjectName}/{result.Reference} · {result.Title} · {result.NativeUrl}");
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
            {
                results.Add($"{reference}: unresolved in the registered Projects.");
            }
        }

        return string.Join('\n', results);
    }

    [GeneratedRegex(@"(?<![\w#&!])(?:[A-Za-z0-9_.:/-]+/)?[#&!][1-9][0-9]*(?![\w])", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectReferences();

    private static ScopeInput ScopeFrom(ChatContext context, TaskProjectData data)
    {
        if (context.TaskId is { } taskId)
        {
            var task = data.Tasks.SingleOrDefault(item => item.Id == taskId)
                ?? throw new InvalidOperationException("The selected Task no longer exists.");
            return new(task.Current.TargetBranch, task.Current.Sources.Select(item => item.Source).ToArray(),
                JsonSerializer.Serialize(task.Current, ChatJsonContext.Default.TaskDefinition));
        }

        if (context.PreparationId is { } requestId)
        {
            var preparation = data.Preparations.SingleOrDefault(item => item.Id == requestId)
                ?? throw new InvalidOperationException("The selected preparation request no longer exists.");
            return new(preparation.EffectiveTarget, preparation.Sources,
                JsonSerializer.Serialize(preparation, ChatJsonContext.Default.TaskPreparation));
        }

        return ScopeInput.Empty;
    }

    private WorkspaceManifest RequireContext(ChatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var manifest = workspace.State.Manifest;
        if (manifest is null || manifest.Projects.FirstOrDefault(item => item.Identity == context.Project) is not { } project
            || (manifest.WorkspaceId != context.WorkspaceId && project.ProjectStateId != context.WorkspaceId)
            || context.TaskId is <= 0 || context.PreparationId == Guid.Empty
            || context.IssueId is <= 0 || context.ReviewId is <= 0
            || (context.Tab is { } tab && !Enum.IsDefined(tab)))
        {
            throw new InvalidOperationException("Select a registered Project and valid Chat scope.");
        }

        var itemCount = (context.TaskId is not null ? 1 : 0)
            + (context.PreparationId is not null ? 1 : 0)
            + (context.IssueId is not null ? 1 : 0)
            + (context.ReviewId is not null ? 1 : 0);
        if (itemCount > 1 || (itemCount == 1 && context.Tab is not null))
        {
            throw new InvalidOperationException("Select a registered Project and valid Chat scope.");
        }

        return manifest;
    }

    private async Task<ChatContext> CanonicalScopeAsync(ChatContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.TaskId is < 0)
        {
            throw new InvalidOperationException("Sample previews do not have agent Chat sessions.");
        }

        var project = RequireContext(context).Projects.Single(item => item.Identity == context.Project);
        if (taskPreviews is not null && context.PreparationId is not null)
        {
            var location = TaskPreparationService.ProjectLocation(workspace.State, project.Identity);
            var sample = await taskPreviews.ReadAsync(project.ProjectStateId, project.Identity, location.Checkout, cancellationToken)
                .ConfigureAwait(false);
            if (sample.Preparations.Any(item => item.Id == context.PreparationId))
            {
                throw new InvalidOperationException("Sample previews do not have agent Chat sessions.");
            }
        }

        return context with { WorkspaceId = project.ProjectStateId, };
    }

    private async Task<ChatProjectData> ReadProjectAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var location = TaskPreparationService.ProjectLocation(workspace.State, project);
        if (!store.HasStoredConversation(location.ProjectStateId, project, location.Checkout))
        {
            return ChatProjectData.Empty(location.ProjectStateId, project);
        }

        var data = await taskStore.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        return await store.ReadProjectAsync(location.ProjectStateId, project, location.Checkout, cancellationToken,
            LegacyTaskState.LegacyIds(data)).ConfigureAwait(false);
    }

    private async Task<IChatProjectClaim> ClaimProjectAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var location = TaskPreparationService.ProjectLocation(workspace.State, project);
        var data = await taskStore.ReadAsync(location.ProjectStateId, project, location.Checkout, cancellationToken).ConfigureAwait(false);
        return await store.ClaimProjectAsync(location.ProjectStateId, project, location.Checkout, cancellationToken,
            LegacyTaskState.LegacyIds(data)).ConfigureAwait(false);
    }

    private DevAgents.Agents.ResolvedOutputLanguage ResolveChatLanguage()
    {
        return DevAgents.Agents.OutputLanguageResolver.Resolve(
            null,
            appearance?.State.ResolvedCulture ?? System.Globalization.CultureInfo.CurrentUICulture.Name);
    }

    private ChatMessage Message(string author, string text, string? runId = null, IReadOnlyList<ChatQuestion>? questions = null,
        ChatActionEvent? actionEvent = null)
    {
        return new(Guid.NewGuid(), time.GetUtcNow(), author, text, runId, questions, actionEvent);
    }

    private static string RecentHistory(IChatProjectClaim claim, ChatContext scope)
    {
        var messages = claim.Data.Conversation(scope).TakeLast(20).ToArray();
        return JsonSerializer.Serialize(messages, ChatJsonContext.Default.ChatMessageArray);
    }

    private static Task AppendAsync(IChatProjectClaim claim, ChatContext scope, ChatMessage message, in CancellationToken cancellationToken)
    {
        return claim.WriteAsync(claim.Data with { Messages = [.. claim.Data.Messages, new ScopedChatMessage(scope, message),], },
            cancellationToken);
    }

    private static ChatProposal Current(ChatProjectData data, ChatContext context, Guid id, int revision)
    {
        var current = data.Proposals.Where(item => item.Decision.Id == id && item.Decision.Context == context)
            .MaxBy(item => item.Decision.Revision);
        if (current is null || current.Decision.Revision != revision)
        {
            throw new InvalidOperationException("The decision is obsolete or belongs to a different conversation.");
        }

        return current;
    }

    private static Task AddProposalAsync(IChatProjectClaim claim, ChatProposal proposal, ChatProposal? prior,
        in CancellationToken cancellationToken)
    {
        var items = claim.Data.Proposals.Select(item => prior is not null && item == prior
            ? item with { Decision = item.Decision with { State = ChatDecisionState.Superseded, }, } : item);
        return claim.WriteAsync(claim.Data with { Proposals = [.. items, proposal,], }, cancellationToken);
    }

    private static Task ReplaceAsync(IChatProjectClaim claim, ChatProposal proposal, in CancellationToken cancellationToken)
    {
        return claim.WriteAsync(claim.Data with
        {
            Proposals = claim.Data.Proposals.Select(item =>
                item.Decision.Id == proposal.Decision.Id && item.Decision.Revision == proposal.Decision.Revision
                    ? proposal : item).ToArray(),
        },
            cancellationToken);
    }

    private static Task UpdateAsync(IChatProjectClaim claim, ChatProposal proposal, ChatDecisionState state, string diagnostic,
        in CancellationToken cancellationToken, NativeIssue? issue = null)
    {
        return ReplaceAsync(claim, proposal with
        {
            Decision = proposal.Decision with
            {
                State = state,
                Issue = issue ?? proposal.Decision.Issue,
                Diagnostic = diagnostic,
            },
        }, cancellationToken);
    }

    private static bool IsExpectedFailure(Exception exception)
    {
        return exception is IOException or InvalidOperationException or ArgumentException or InvalidDataException
            or UnauthorizedAccessException or JsonException or HttpRequestException or TimeoutException or KeyNotFoundException
            or FormatException;
    }

    private sealed record ScopeInput(string? Branch, IReadOnlyList<TaskIssueSelection> Sources, string Text,
        NativeIssueDiscussion? Discussion = null)
    {
        internal static readonly ScopeInput Empty = new(null, [], "");
    }

    private sealed record CapturedEvidence(ChatProjectContext Project, string Text, string Digest);
}