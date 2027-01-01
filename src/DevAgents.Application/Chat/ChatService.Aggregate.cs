// -----------------------------------------------------------------------
// <copyright file="ChatService.Aggregate.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;

using DevAgents.Agents.Chat;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
    public async Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var history = await store.ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        var pending = await ReadAggregatePendingAsync(scope, cancellationToken).ConfigureAwait(false);
        history = await TryFinishArchivedAggregateConversationAsync(scope, history, pending, cancellationToken)
            .ConfigureAwait(false);
        return new(scope, history.VisibleMessages, pending, agents.InteractiveBusy);
    }

    private async Task<AggregateChatHistory> TryFinishArchivedAggregateConversationAsync(
        AggregateChatScope scope,
        AggregateChatHistory history,
        IReadOnlyList<ChatDecision> pending,
        CancellationToken cancellationToken)
    {
        var messages = history.VisibleMessages;
        if (messages.Count == 0 || pending.Count > 0 || messages[^1].LaunchPlan is not null)
        {
            return history;
        }

        var (sessionId, runtime, profile) = ResolveResumeSession(messages);
        if (runtime is null || string.IsNullOrWhiteSpace(sessionId))
        {
            return history;
        }

        var workingDirectory = store.GetAggregateWorkingDirectory();
        bool archived;
        try
        {
            archived = await agents.IsSessionArchivedAsync(
                    runtime.Value, sessionId, workingDirectory, profile, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsExpectedFailure(exception))
        {
            return history;
        }

        if (!archived)
        {
            return history;
        }

        IReadOnlyList<AgentSessionRef> sessionsToArchive = Array.Empty<AgentSessionRef>();
        AggregateChatHistory resultHistory;
        var claim = await store.ClaimAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var currentMessages = claim.Data.VisibleMessages;
            if (currentMessages.Count == 0)
            {
                return claim.Data;
            }

            var (currentSessionId, currentRuntime, _) = ResolveResumeSession(currentMessages);
            if (currentRuntime != runtime || !string.Equals(currentSessionId, sessionId, StringComparison.Ordinal))
            {
                return claim.Data;
            }

            sessionsToArchive = AgentSessionRef.FromMessages(currentMessages, workingDirectory);
            resultHistory = claim.Data with { VisibleFrom = claim.Data.Messages.Count, };
            await claim.WriteAsync(resultHistory, cancellationToken).ConfigureAwait(false);
        }

        await agents.ArchiveSessionsAsync(sessionsToArchive, CancellationToken.None).ConfigureAwait(false);
        return resultHistory;
    }

    public async Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        IReadOnlyList<AgentSessionRef> sessionsToArchive = Array.Empty<AgentSessionRef>();
        var claim = await store.ClaimAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            sessionsToArchive = AgentSessionRef.FromMessages(claim.Data.VisibleMessages, store.GetAggregateWorkingDirectory());
            if (claim.Data.VisibleFrom != claim.Data.Messages.Count)
            {
                await claim.WriteAsync(claim.Data with { VisibleFrom = claim.Data.Messages.Count, }, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        await agents.ArchiveSessionsAsync(sessionsToArchive, CancellationToken.None).ConfigureAwait(false);
        return await ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
    }

    public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return SendAggregateModeAsync(scope, ChatModeId.Ask, text, cancellationToken);
    }

    public Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        return SendAggregateCoreAsync(scope, mode, text, null, cancellationToken, images);
    }

    public Task<AggregateChatSnapshot> StreamAggregateAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        IProgress<string>? preview, CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        return SendAggregateCoreAsync(scope, mode, text, null, cancellationToken, images, preview);
    }

    public Task<AggregateChatSnapshot> PlanProjectAsync(AggregateChatScope scope, ProjectDestination destination, string text,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        return SendAggregateCoreAsync(scope, ChatModeId.PlanProject, text, destination, cancellationToken);
    }

    private async Task<AggregateChatSnapshot> SendAggregateCoreAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        ProjectDestination? destination, CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null,
        IProgress<string>? preview = null)
    {
        ArgumentNullException.ThrowIfNull(scope);
        if (!Enum.IsDefined(mode) || !_modes.IsAllowed(scope, mode))
        {
            throw new InvalidOperationException($"Chat mode {mode} is not available in this aggregate scope.");
        }

        if (images is { Count: > 0, } && mode is not (ChatModeId.Ask or ChatModeId.BacklogTriage))
        {
            throw new InvalidOperationException("Switch to Ask to send images with your message.");
        }

        var definition = _modes.Find(mode) ?? throw new InvalidOperationException($"Unknown Chat mode {mode}.");
        var trimmed = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (definition.InputRequirement == ChatModeInputRequirement.Required && trimmed is null)
        {
            throw new ArgumentException("A message is required for this Chat mode.", nameof(text));
        }

        if (mode == ChatModeId.PlanProject)
        {
            if (destination is null)
            {
                throw new InvalidOperationException("Choose a project destination in the Chat composer first.");
            }

            var choices = await workspace.ProjectDestinationsAsync(scope, cancellationToken).ConfigureAwait(false);
            choices.ValidateDestination(destination, scope);
        }

        var ownerText = trimmed ?? CanonicalDirectiveForMode(mode);
        await workspace.CheckAggregateChatTextAsync(ownerText, cancellationToken).ConfigureAwait(false);
        var claim = await store.ClaimAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            if (destination is not null)
            {
                var previous = FindApprovedProject(claim.Data.Messages, destination);
                if (previous?.ApprovedRevision is not null || previous?.Published is true)
                {
                    var notice = Message("Harness", "Resume the approved upload first. Continue revisions in Project Chat.",
                        modeId: ChatModeId.PlanProject) with
                    {
                        LaunchPlan = previous,
                    };
                    await AppendAggregateAsync(claim, notice, cancellationToken).ConfigureAwait(false);
                    return new(scope, claim.Data.VisibleMessages, [], agents.InteractiveBusy);
                }

                RequireUnusedCheckout(destination);
            }

            await AppendAggregateAsync(claim, Message("Owner", ownerText, modeId: mode, isPresetTrigger: trimmed is null),
                cancellationToken).ConfigureAwait(false);
            try
            {
                if (mode == ChatModeId.RecentDigest)
                {
                    var digest = await BuildAggregateRecentDigestAsync(scope, cancellationToken).ConfigureAwait(false);
                    await HandleAggregateDeterministicDigestAsync(claim, scope, mode, digest, trimmed,
                        "Recent digest", cancellationToken).ConfigureAwait(false);
                }
                else if (mode == ChatModeId.AuditSettings)
                {
                    var settingsScope = ResolveAggregateSettingsScope(scope);
                    var digest = await BuildScopeSettingsAuditDigestAsync(settingsScope, cancellationToken).ConfigureAwait(false);
                    await HandleAggregateDeterministicDigestAsync(claim, scope, mode, digest, trimmed,
                        "Deterministic Settings audit", cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await RunAggregateAiTurnAsync(claim, scope, mode, null, cancellationToken, destination, images, preview)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                await AppendAggregateAsync(claim, Message("Harness", "The Chat operation was interrupted. Retry the request.",
                        actionEvent: new(ChatEventKind.Warning, "Response stopped"), modeId: mode),
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                var reason = DescribeFailure(exception, mode, images is { Count: > 0, });
                await AppendAggregateAsync(claim, Message("Harness", reason,
                        actionEvent: new(ChatEventKind.Failure, reason), modeId: mode),
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }

        return await ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunAggregateAiTurnAsync(IAggregateChatClaim claim, AggregateChatScope scope, ChatModeId mode,
        string? extraDirective, CancellationToken cancellationToken, ProjectDestination? destination = null,
        IReadOnlyList<ChatImage>? images = null, IProgress<string>? preview = null)
    {
        var context = destination is not null
            ? "The owner has selected all local and remote settings in the composer. Only plan the project contents."
            : await AggregateContextAsync(scope, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(extraDirective))
        {
            context = $"{context}\n\n{extraDirective}";
        }

        var turns = claim.Data.VisibleMessages.TakeLast(20)
            .Select(item => item.LaunchPlan is null ? item : item with { Text = item.LaunchPlan.Brief, LaunchPlan = null, });
        var history = JsonSerializer.Serialize(turns.ToArray(), ChatJsonContext.Default.ChatMessageArray);
        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var settingsScope = ResolveAggregateSettingsScope(scope);
        var outputLanguage = ResolveChatLanguage();
        var availableModes = _modes.GetAggregateModes(scope).Select(item => item.Id).ToArray();
        var prompt = ChatPromptBuilder.BuildAggregatePrompt(scope, context, history, outputLanguage, mode, availableModes);
        await workspace.CheckAggregateChatTextAsync(prompt, cancellationToken).ConfigureAwait(false);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(settingsScope, AgentRole.Chat);
        var workingDirectory = store.GetAggregateWorkingDirectory();
        var stream = new ChatReplyPreview(preview,
            text => workspace.ReadSafePreviewAsync(null, text, cancellationToken));
        await using var previewLifetime = stream.ConfigureAwait(false);
        var result = await agents.AnalyzeChatAsync(workingDirectory, prompt,
            destination is null ? ChatReplySchema.CreateSchema() : ChatReplySchema.CreateProjectSchema(),
            roleAssignment, ResolveResumeSession(claim.Data.VisibleMessages), cancellationToken, images: images,
            progress: preview is null ? null : stream)
            .ConfigureAwait(false);
        try
        {
            if (result.GetCompleteResponse() is not { } response)
            {
                throw new InvalidOperationException(images is not { Count: > 0, }
                    ? "The interactive runtime did not return a complete response."
                    : "Image request failed. Check the runtime connection and choose a model that supports images.");
            }

            var (replyText, questions, suggestedSwitch) = ChatReplyParser.ParseDetailed(response);
            var validSwitch = FilterModeSwitch(mode, suggestedSwitch,
                suggestedSwitch is not null && _modes.IsAllowed(scope, suggestedSwitch.TargetMode));
            await workspace.CheckAggregateChatTextAsync(replyText, cancellationToken).ConfigureAwait(false);
            var message = Message("Agent", replyText, result.RunId, questions,
                modeId: mode, suggestedModeSwitch: validSwitch, runtime: result.Runtime, modelId: result.ModelId,
                reasoningEffort: result.ReasoningEffort, tokenUsage: result.TokenUsage, sessionId: result.SessionId,
                profileDirectory: result.ProfileDirectory);
            if (destination is not null && ProjectDestinations.Parse(response, destination) is { } plan)
            {
                var previous = FindApprovedProject(claim.Data.Messages, destination);
                plan = plan with { RepositoryId = previous?.RepositoryId, OperationId = previous?.OperationId ?? message.Id, };
                var choices = await workspace.ProjectDestinationsAsync(scope, cancellationToken).ConfigureAwait(false);
                choices.Validate(plan, scope);
                var planText = ProjectDestinations.Preview(plan);
                await workspace.CheckAggregateChatTextAsync(planText, cancellationToken).ConfigureAwait(false);
                message = message with { Text = replyText + "\n\n" + planText, LaunchPlan = plan, Questions = null, };
            }

            await AppendAggregateAsync(claim, message, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            var persisted = AgentSessionRef.FromMessages(claim.Data.VisibleMessages, workingDirectory).ToHashSet();
            await ArchiveIfUnpersistedAsync(result, persisted, workingDirectory).ConfigureAwait(false);
            throw;
        }
    }

    private static WorkspaceSettingsScope ResolveAggregateSettingsScope(AggregateChatScope scope)
    {
        return new(scope.WorkspacePath, Provider: scope.Provider, Server: scope.Server, NamespacePath: scope.GroupPath);
    }

    private async Task HandleAggregateDeterministicDigestAsync(
        IAggregateChatClaim claim,
        AggregateChatScope scope,
        ChatModeId mode,
        string digest,
        string? customText,
        string aiContextHeading,
        CancellationToken cancellationToken)
    {
        await AppendAggregateAsync(claim, Message("Harness", digest, modeId: mode), cancellationToken)
            .ConfigureAwait(false);
        if (customText is null)
        {
            return;
        }

        await RunAggregateAiTurnAsync(claim, scope, mode,
                $"{aiContextHeading}:\n{digest}\n\nOwner request: {customText}", cancellationToken)
            .ConfigureAwait(false);
    }

    private static Task AppendAggregateAsync(IAggregateChatClaim claim, ChatMessage message, in CancellationToken cancellationToken)
    {
        return claim.WriteAsync(claim.Data with { Messages = [.. claim.Data.Messages, message,], }, cancellationToken);
    }

    private async Task<IReadOnlyList<ChatDecision>> ReadAggregatePendingAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var state = workspace.State;
        if (state.Root is null || state.Manifest is null || !MatchesWorkspace(scope, state.Root))
        {
            return [];
        }

        var matchingProjects = state.Manifest.Projects.Where(project => MatchesGroup(scope, project)).ToArray();
        var pendingReads = await Task.WhenAll(matchingProjects.Select(async project =>
        {
            try
            {
                var data = await ReadProjectAsync(project.Identity, cancellationToken).ConfigureAwait(false);
                return data.Proposals.Select(item => item.Decision).Where(decision => decision.RequiresAttention()).ToArray();
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                return [];
            }
        })).ConfigureAwait(false);
        var pending = pendingReads.SelectMany(items => items).ToArray();

        return string.Equals(workspace.State.Root, state.Root, StringComparison.Ordinal) ? pending : [];
    }

    private async Task<string> AggregateContextAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var workspaces = await workspace.ReadRecentWorkspacesAsync(cancellationToken).ConfigureAwait(false);
        var matching = workspaces.Where(item => MatchesWorkspace(scope, item.Path)).ToArray();
        var previews = await Task.WhenAll(matching.Select(async item =>
        {
            if (!item.Available)
            {
                return (Item: item, Preview: (WorkspaceCatalogPreview?)null, Failed: false);
            }

            try
            {
                return (Item: item, Preview: (WorkspaceCatalogPreview?)await workspace.ReadCatalogPreviewAsync(item.Path, cancellationToken)
                    .ConfigureAwait(false), Failed: false);
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                return (Item: item, Preview: (WorkspaceCatalogPreview?)null, Failed: true);
            }
        })).ConfigureAwait(false);

        var summary = new StringBuilder();
        foreach (var entry in previews)
        {
            summary.AppendLine(entry.Item.Name);
            if (!entry.Item.Available)
            {
                summary.AppendLine("  Folder unavailable.");
                continue;
            }

            if (entry.Failed || entry.Preview is null)
            {
                summary.AppendLine("  Local Project information currently unavailable.");
                continue;
            }

            foreach (var project in entry.Preview.Projects.Where(project => MatchesGroup(scope, project.Project.Registration)))
            {
                AppendProjectSummary(summary, project);
            }
        }

        return summary.Length == 0 ? "No registered workspaces have been observed in this scope." : summary.ToString();
    }

    private static void AppendProjectSummary(StringBuilder summary, WorkspaceProjectPreview project)
    {
        summary.AppendLine("  Project: " + project.Project.Registration.LastKnownFullName);
        foreach (var issue in project.Project.Issues.Issues.Where(item => item.Issue.IsOpen).Take(20))
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"    Issue #{issue.Issue.Number}: {issue.Issue.Title}");
        }

        foreach (var task in project.Tasks.Take(20))
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"    Task {task.Reference}: {task.Current.Title}");
        }

        foreach (var review in project.Reviews.Take(20))
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"    Review {review.Reference}: {review.NativeUrl}");
        }
    }

    private static bool MatchesWorkspace(AggregateChatScope scope, string path)
    {
        return scope.WorkspacePath is null || WorkspacePaths.SamePath(scope.WorkspacePath, path);
    }

    private static bool MatchesGroup(AggregateChatScope scope, ProjectRegistration project)
    {
        if (scope.GroupPath is null)
        {
            return true;
        }

        var server = RepositoryIdentity.ServerLabel(project.Identity.Provider, project.Identity.ApiBaseUri);
        return project.Identity.Provider == scope.Provider && string.Equals(server, scope.Server, StringComparison.OrdinalIgnoreCase)
            && project.LastKnownFullName.StartsWith(scope.GroupPath + "/", StringComparison.OrdinalIgnoreCase);
    }
}