// -----------------------------------------------------------------------
// <copyright file="ChatService.cs" company="TedToolkit">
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

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Chat;

[Singleton<IChatService>]
internal sealed partial class ChatService(WorkspaceService workspace, IChatProjectStore store, ITaskRepository taskStore,
    TaskPreparationService tasks, IAgentExecutionGateway agents, IssueWorkflow issueAuthor, IGitHubIssuePublisher publisher,
    TimeProvider time, ManagedIssueService managedIssues, IProjectObjectResolver resolver, TaskPreviewStore? taskPreviews = null,
    IAgentActivityService? activity = null, IAppearanceService? appearance = null, IChatModeRegistry? modeRegistry = null,
    ILogger<ChatService>? logger = null, IOptions<ChatPublicationOptions>? publicationOptions = null)
    : IChatService
{
    private readonly IChatModeRegistry _modes = modeRegistry ?? new ChatModeRegistry();

    private readonly ChatPublicationOptions _publicationOptions = publicationOptions?.Value ?? new();

    private readonly ConcurrentDictionary<(string Root, Guid ProjectStateId, RepositoryIdentity Identity),
        IReadOnlyList<ActiveChatSessionSummary>> _activeSessionCache = [];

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
        await AppendAsync(claim, context, Message("Issue Analyst", summary, definition?.Provenance.RunId, modeId: owner.ModeId,
                runtime: definition?.Provenance.Runtime, modelId: definition?.Provenance.ModelId,
                sessionId: definition?.Provenance.SessionId),
                cancellationToken)
            .ConfigureAwait(false);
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
            await agents.ArchiveSessionAsync(run, evidence.Project.Directory, CancellationToken.None).ConfigureAwait(false);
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
                await agents.ArchiveSessionAsync(run, evidence.Project.Directory, CancellationToken.None).ConfigureAwait(false);
                throw new InvalidDataException("The suggested existing Issue is unverified.");
            }

            await AddReuseAsync(claim, context, current, objective, id, revision, owner.Id, prior, duplicate, run.RunId,
                    cancellationToken)
                .ConfigureAwait(false);
            await AppendAsync(claim, context, Message("Issue Author", "An existing Issue covers the objective.", run.RunId,
                    modeId: owner.ModeId, runtime: run.Runtime, modelId: run.ModelId, reasoningEffort: run.ReasoningEffort,
                    tokenUsage: run.TokenUsage, sessionId: run.SessionId, profileDirectory: run.ProfileDirectory),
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
        await AppendAsync(claim, context, Message("Issue Author", "The Issue draft is ready for owner review.", run.RunId,
                modeId: owner.ModeId, runtime: run.Runtime, modelId: run.ModelId, reasoningEffort: run.ReasoningEffort,
                tokenUsage: run.TokenUsage, sessionId: run.SessionId, profileDirectory: run.ProfileDirectory), cancellationToken)
            .ConfigureAwait(false);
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
        await AppendAsync(claim, context, Message("Planner", "The revised Task definition is ready for owner review.", draft.Attempt.RunId,
            modeId: owner.ModeId, runtime: draft.Attempt.Runtime, modelId: draft.Attempt.ModelId,
            reasoningEffort: draft.Attempt.ReasoningEffort, sessionId: draft.Attempt.SessionId), cancellationToken).ConfigureAwait(false);
    }

    private DevAgents.Agents.ResolvedOutputLanguage ResolveChatLanguage()
    {
        return DevAgents.Agents.OutputLanguageResolver.Resolve(
            null,
            appearance?.State.ResolvedCulture ?? System.Globalization.CultureInfo.CurrentUICulture.Name);
    }

    private ChatMessage Message(string author, string text, string? runId = null, IReadOnlyList<ChatQuestion>? questions = null,
        ChatActionEvent? actionEvent = null, ChatModeId? modeId = null, ChatModeSwitchSuggestion? suggestedModeSwitch = null,
        bool isPresetTrigger = false, RuntimeKind? runtime = null, string? modelId = null, string? reasoningEffort = null,
        AgentTokenUsage? tokenUsage = null, string? sessionId = null, string? profileDirectory = null,
        BranchAuditPlan? auditPlan = null)
    {
        return new(Guid.NewGuid(), time.GetUtcNow(), author, text, runId, questions, actionEvent, modeId,
            suggestedModeSwitch, isPresetTrigger, runtime, modelId, reasoningEffort, tokenUsage, sessionId, profileDirectory,
            auditPlan);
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
}