// -----------------------------------------------------------------------
// <copyright file="ChatService.Context.cs" company="TedToolkit">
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
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Issues;
using DevAgents.Application.Projects;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Logging;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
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
        data = await TryFinishArchivedConversationAsync(context, data, messages, cancellationToken).ConfigureAwait(false);
        messages = data.Conversation(context);
        var visibleMessageIds = messages.Select(item => item.Id).ToHashSet();
        return new(context, messages,
            data.Proposals.Where(item => item.Decision.Context == context
                && (visibleMessageIds.Contains(item.SourceMessageId) || item.Decision.RequiresAttention()))
                .Select(item => item.Decision).ToArray(),
            pending, agents.InteractiveBusy);
    }

    private async Task<ChatProjectData> TryFinishArchivedConversationAsync(
        ChatContext context,
        ChatProjectData data,
        IReadOnlyList<ChatMessage> messages,
        CancellationToken cancellationToken)
    {
        if (messages.Count == 0
            || data.Proposals.Any(item => item.Decision.Context == context && item.Decision.RequiresAttention()))
        {
            return data;
        }

        var (sessionId, runtime, profile) = ResolveResumeSession(messages);
        if (runtime is null || string.IsNullOrWhiteSpace(sessionId))
        {
            return data;
        }

        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        bool archived;
        try
        {
            archived = await agents.IsSessionArchivedAsync(
                    runtime.Value, sessionId, location.Checkout, profile, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            return data;
        }

        if (!archived)
        {
            return data;
        }

        IReadOnlyList<AgentSessionRef> sessionsToArchive = Array.Empty<AgentSessionRef>();
        ChatProjectData resultData;
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var currentMessages = claim.Data.Conversation(context);
            if (currentMessages.Count == 0
                || claim.Data.Proposals.Any(item => item.Decision.Context == context && item.Decision.RequiresAttention()))
            {
                return claim.Data;
            }

            var (currentSessionId, currentRuntime, _) = ResolveResumeSession(currentMessages);
            if (currentRuntime != runtime || !string.Equals(currentSessionId, sessionId, StringComparison.Ordinal))
            {
                return claim.Data;
            }

            sessionsToArchive = AgentSessionRef.FromMessages(currentMessages, location.Checkout);
            var cleared = claim.Data.ClearConversation(context);
            if (!ReferenceEquals(cleared, claim.Data))
            {
                await claim.WriteAsync(cleared, cancellationToken).ConfigureAwait(false);
                InvalidateActiveSessionCache(context.Project);
            }

            resultData = cleared;
        }

        await agents.ArchiveSessionsAsync(sessionsToArchive, CancellationToken.None).ConfigureAwait(false);
        return resultData;
    }

    public async Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        RequireContext(context);
        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        IReadOnlyList<AgentSessionRef> sessionsToArchive = Array.Empty<AgentSessionRef>();
        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            RequireContext(context);
            sessionsToArchive = AgentSessionRef.FromMessages(claim.Data.Conversation(context), location.Checkout);
            var cleared = claim.Data.ClearConversation(context);
            if (!ReferenceEquals(cleared, claim.Data))
            {
                await claim.WriteAsync(cleared, cancellationToken).ConfigureAwait(false);
                InvalidateActiveSessionCache(context.Project);
            }
        }

        await agents.ArchiveSessionsAsync(sessionsToArchive, CancellationToken.None).ConfigureAwait(false);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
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

        if (intent == ChatIntent.PrepareIssue
            && context.Project.Provider is not (RepositoryPlatform.GitHub or RepositoryPlatform.GitLab))
        {
            throw new InvalidOperationException("Chat Issue publication currently supports GitHub and GitLab Projects.");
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

    private Task DiscussAsync(IChatProjectClaim claim, ChatContext context, string ownerText, in CancellationToken cancellationToken)
    {
        return DiscussWithModeAsync(claim, context, ownerText, ChatModeId.Ask, extraDirective: null, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Chat reply completed for {ObjectKind} ({ObjectId}), run {RunId}.")]
    private static partial void LogChatReplyCompleted(ILogger logger, string objectKind, int objectId, string runId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chat reply incomplete for {ObjectKind} ({ObjectId}): {Status}.")]
    private static partial void LogChatReplyIncomplete(ILogger logger, string objectKind, int objectId, string status);

    private async Task<CapturedEvidence> CaptureLocalAsync(ChatContext context, ScopeInput scope, CancellationToken cancellationToken)
    {
        var result = await workspace.WithLocalChatProjectAsync(context, scope.Branch, (project, _) =>
            Task.FromResult(Evidence(context, project, scope)), cancellationToken).ConfigureAwait(false);
        var issueTitles = string.Join("\n", result.Project.Issues.Select(issue => issue.Title));
        await workspace.CheckChatTextAsync(context, result.Text + issueTitles, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<CapturedEvidence> CaptureAsync(ChatContext context, ScopeInput scope, CancellationToken cancellationToken,
        Projects.ProjectContextRole contextRole = Projects.ProjectContextRole.Chat)
    {
        var result = await workspace.WithChatProjectAsync(context, scope.Branch, (project, _, _) =>
            Task.FromResult(Evidence(context, project, scope, contextRole)), cancellationToken,
            discussionIssueId: scope.Discussion?.Source.IssueId).ConfigureAwait(false);
        var issueTitles = string.Join("\n", result.Project.Issues.Select(issue => issue.Title));
        await workspace.CheckChatTextAsync(context, result.Text + issueTitles, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private static CapturedEvidence Evidence(ChatContext context, ChatProjectContext project, ScopeInput scope,
        Projects.ProjectContextRole contextRole = Projects.ProjectContextRole.Chat)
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
            ? Projects.ProjectContextMapBuilder.BuildPromptContext(setup, contextRole)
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
                    ResolveProjectSettingsScope(context.Project),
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

    private sealed record ScopeInput(string? Branch, IReadOnlyList<TaskIssueSelection> Sources, string Text,
        NativeIssueDiscussion? Discussion = null)
    {
        internal static readonly ScopeInput Empty = new(null, [], "");
    }

    private sealed record CapturedEvidence(ChatProjectContext Project, string Text, string Digest);
}