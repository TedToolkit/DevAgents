// -----------------------------------------------------------------------
// <copyright file="ChatService.Modes.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text;

using DevAgents.Agents.Chat;
using DevAgents.Application.Activity;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
    public async Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
        int? expectedRevision, CancellationToken cancellationToken)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        if (!Enum.IsDefined(mode) || !_modes.IsAllowed(context, mode))
        {
            throw new InvalidOperationException($"Chat mode {mode} is not available in this scope.");
        }

        var definition = _modes.Find(mode) ?? throw new InvalidOperationException($"Unknown Chat mode {mode}.");
        var trimmed = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (definition.InputRequirement == ChatModeInputRequirement.Required && trimmed is null)
        {
            throw new ArgumentException("A message is required for this Chat mode.", nameof(text));
        }

        var ownerText = trimmed ?? CanonicalDirectiveForMode(mode);
        if (context.PreparationId is not null)
        {
            await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        }

        var claim = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (claim.ConfigureAwait(false))
        {
            var prior = proposalId is not null
                ? Current(claim.Data, context, proposalId.Value, expectedRevision ?? 0)
                : null;
            if (prior is not null && prior.Decision.State != ChatDecisionState.Pending)
            {
                throw new InvalidOperationException("Only a current pending decision can be revised.");
            }

            await workspace.CheckChatTextAsync(context, ownerText, cancellationToken).ConfigureAwait(false);
            var owner = Message("Owner", ownerText, modeId: mode, isPresetTrigger: trimmed is null);
            await AppendAsync(claim, context, owner, cancellationToken).ConfigureAwait(false);
            try
            {
                await ProcessModeAsync(claim, context, owner, mode, trimmed, prior, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await AppendAsync(claim, context, Message("Harness", "The Chat operation was interrupted. Retry the request.",
                        actionEvent: new(ChatEventKind.Warning, "Response stopped"), modeId: mode),
                    CancellationToken.None).ConfigureAwait(false);
                throw;
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                await AppendAsync(claim, context,
                    Message("Harness", "The Chat operation could not complete. Check the current Project and runtime.",
                        actionEvent: new(ChatEventKind.Failure, "Chat operation failed"), modeId: mode),
                    CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException("The Chat operation could not complete. Check the current Project and runtime.");
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessModeAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner, ChatModeId mode,
        string? customText, ChatProposal? prior, CancellationToken cancellationToken)
    {
        switch (mode)
        {
            case ChatModeId.RecentDigest:
                await HandleProjectRecentDigestAsync(claim, context, mode, customText, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.ExplainBlockers:
                await HandleExplainBlockersAsync(claim, context, mode, customText, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.AuditSetup:
                await HandleAuditSetupAsync(claim, context, mode, customText, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.AuditSettings:
                await HandleProjectAuditSettingsAsync(claim, context, mode, customText, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.DraftIssue:
            case ChatModeId.FollowUpIssue:
                await PrepareIssueAsync(claim, context, owner, prior, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.ReviseTask:
                await PrepareTaskAsync(claim, context, owner, prior, cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.ClarifyPreparation:
                var preparation = await tasks.ClarifyAsync(context, owner.Id, owner.Text, cancellationToken).ConfigureAwait(false);
                await AppendAsync(claim, context, Message("Harness", $"Preparation {preparation.Status}. {preparation.Diagnostic}"
                        + string.Join("\n", preparation.Questions.Select(item => item.Question)), modeId: mode),
                    cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.AnalyzeIssueDefinition:
                await AnalyzeIssueDefinitionAsync(claim, context, owner, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await DiscussWithModeAsync(claim, context, owner.Text, mode, extraDirective: null, cancellationToken)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async Task HandleProjectRecentDigestAsync(IChatProjectClaim claim, ChatContext context, ChatModeId mode,
        string? customText, CancellationToken cancellationToken)
    {
        var digest = await BuildProjectRecentDigestAsync(claim, context, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, digest, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Harness", digest, modeId: mode), cancellationToken).ConfigureAwait(false);

        if (customText is null)
        {
            return;
        }

        await DiscussWithModeAsync(claim, context, customText, mode,
            $"Deterministic recent digest:\n{digest}", cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleExplainBlockersAsync(IChatProjectClaim claim, ChatContext context, ChatModeId mode,
        string? customText, CancellationToken cancellationToken)
    {
        var digest = await BuildTaskBlockersDigestAsync(claim, context, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, digest, cancellationToken).ConfigureAwait(false);
        var suggestion = customText is null
            ? FilterProjectModeSwitch(context, mode, new(
                ChatModeId.ReviseTask,
                "Propose a Task Definition revision if scope or criteria need adjustment.",
                null))
            : null;
        await AppendAsync(claim, context, Message(
                "Harness",
                digest,
                modeId: mode,
                suggestedModeSwitch: suggestion),
            cancellationToken).ConfigureAwait(false);

        if (customText is null)
        {
            return;
        }

        await DiscussWithModeAsync(claim, context, customText, mode,
            $"Deterministic Task blocker summary:\n{digest}", cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleAuditSetupAsync(IChatProjectClaim claim, ChatContext context, ChatModeId mode,
        string? customText, CancellationToken cancellationToken)
    {
        var digest = await BuildSetupAuditDigestAsync(context, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, digest, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Harness", digest, modeId: mode), cancellationToken).ConfigureAwait(false);

        if (customText is null)
        {
            return;
        }

        await DiscussWithModeAsync(claim, context, customText, mode,
            $"Deterministic Setup audit:\n{digest}", cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleProjectAuditSettingsAsync(IChatProjectClaim claim, ChatContext context, ChatModeId mode,
        string? customText, CancellationToken cancellationToken)
    {
        var settingsScope = new WorkspaceSettingsScope(workspace.State.Root, ProjectStateId: context.WorkspaceId);
        var digest = await BuildScopeSettingsAuditDigestAsync(settingsScope, cancellationToken).ConfigureAwait(false);
        await workspace.CheckChatTextAsync(context, digest, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Harness", digest, modeId: mode), cancellationToken).ConfigureAwait(false);

        if (customText is null)
        {
            return;
        }

        await DiscussWithModeAsync(claim, context, customText, mode,
            $"Deterministic Settings audit:\n{digest}", cancellationToken).ConfigureAwait(false);
    }

    private async Task DiscussWithModeAsync(IChatProjectClaim claim, ChatContext context, string ownerText, ChatModeId mode,
        string? extraDirective, CancellationToken cancellationToken)
    {
        var scope = await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var evidence = scope.Sources.Count == 0 && scope.Discussion is null
            ? await CaptureLocalAsync(context, scope, cancellationToken).ConfigureAwait(false)
            : await CaptureAsync(context, scope, cancellationToken).ConfigureAwait(false);
        var history = RecentHistory(claim, context);
        var references = await ReferenceContextAsync(context, ownerText, cancellationToken).ConfigureAwait(false);
        await workspace.ReloadScopeOverridesAsync(cancellationToken).ConfigureAwait(false);
        var outputLanguage = ResolveChatLanguage();
        var availableModes = _modes.GetModes(context).Select(item => item.Id).ToArray();
        var evidenceText = string.IsNullOrWhiteSpace(extraDirective)
            ? evidence.Text
            : $"{evidence.Text}\n\n{extraDirective}";
        var prompt = ChatPromptBuilder.BuildProjectPrompt(context, evidenceText, references, history, outputLanguage,
            mode, availableModes);
        await workspace.CheckChatTextAsync(context, prompt, cancellationToken).ConfigureAwait(false);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Chat);
        var result = await agents.AnalyzeAsync(evidence.Project.Directory, prompt, null,
            ChatReplySchema.CreateSchema(), null, cancellationToken,
            usesInteractiveSlot: true, roleAssignment: roleAssignment).ConfigureAwait(false);
        var response = result.FinalResponse;
        if (result.Status != AgentRunStatus.Completed || result.IsPartial || string.IsNullOrWhiteSpace(response))
        {
            await agents.ArchiveSessionAsync(result, evidence.Project.Directory, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("The interactive runtime did not return a complete response.");
        }

        var (replyText, questions, suggestedSwitch) = ChatReplyParser.ParseDetailed(response);
        var validSwitch = FilterProjectModeSwitch(context, mode, suggestedSwitch);
        await workspace.CheckChatTextAsync(context, replyText, cancellationToken).ConfigureAwait(false);
        await AppendAsync(claim, context, Message("Agent", replyText, result.RunId, questions,
            modeId: mode, suggestedModeSwitch: validSwitch, runtime: result.Runtime, modelId: result.ModelId,
            reasoningEffort: result.ReasoningEffort, tokenUsage: result.TokenUsage, sessionId: result.SessionId),
            cancellationToken).ConfigureAwait(false);
        await AgentActivityPublisher.TryPublishAsync(
            activity,
            AgentActivityRole.Architect,
            AgentActivityEventKind.ChatReplyReceived,
            AgentActivityAttention.Informational,
            CreateChatTarget(context, openChat: true),
            time,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> BuildProjectRecentDigestAsync(IChatProjectClaim claim, ChatContext context,
        CancellationToken cancellationToken)
    {
        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        var taskView = await tasks.ReadLocalInWorkspaceAsync(workspace.State.Root ?? "", location.ProjectStateId,
            context.Project, cancellationToken).ConfigureAwait(false);
        var recentEvents = (activity?.State.Messages ?? [])
            .Where(item => !item.IsSample && item.Target.Project == context.Project)
            .OrderByDescending(item => item.Timestamp)
            .Take(8)
            .ToArray();
        var pendingDecisions = claim.Data.Proposals
            .Select(item => item.Decision)
            .Where(decision => decision.RequiresAttention())
            .ToArray();

        var builder = new StringBuilder();
        builder.AppendLine("### Recent Activity Digest");
        AppendActivitySection(builder, recentEvents);
        AppendTasksSection(builder, taskView.Tasks, taskView.Preparations);
        AppendPendingDecisionsSection(builder, pendingDecisions);
        return builder.ToString().TrimEnd();
    }

    private async Task<string> BuildAggregateRecentDigestAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        var recentEvents = (activity?.State.Messages ?? [])
            .Where(item => !item.IsSample && MatchesActivityScope(scope, item.Target))
            .OrderByDescending(item => item.Timestamp)
            .Take(10)
            .ToArray();
        var pendingDecisions = await ReadAggregatePendingAsync(scope, cancellationToken).ConfigureAwait(false);

        var workspaces = await workspace.ReadRecentWorkspacesAsync(cancellationToken).ConfigureAwait(false);
        var matchingWorkspaces = workspaces.Where(item => item.Available && MatchesWorkspace(scope, item.Path)).ToArray();
        var previews = await Task.WhenAll(matchingWorkspaces.Select(async item =>
        {
            try
            {
                return await workspace.ReadCatalogPreviewAsync(item.Path, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsExpectedFailure(exception))
            {
                return null;
            }
        })).ConfigureAwait(false);

        var builder = new StringBuilder();
        builder.AppendLine("### Recent Activity Digest");
        AppendActivitySection(builder, recentEvents);

        var attentionTasks = previews
            .Where(preview => preview is not null)
            .SelectMany(preview => preview!.Projects)
            .Where(project => MatchesGroup(scope, project.Project.Registration))
            .SelectMany(project => project.Tasks.Select(task => (Project: project.Project.Registration.LastKnownFullName, Task: task)))
            .ToArray();

        if (attentionTasks.Length > 0)
        {
            builder.AppendLine()
                .AppendLine("**Observed Tasks**");
            foreach (var entry in attentionTasks.Take(10))
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"- {entry.Project} {entry.Task.Reference}: {entry.Task.Current.Title}");
            }
        }

        AppendPendingDecisionsSection(builder, pendingDecisions);
        return builder.ToString().TrimEnd();
    }

    private async Task<string> BuildTaskBlockersDigestAsync(IChatProjectClaim claim, ChatContext context,
        CancellationToken cancellationToken)
    {
        if (context.TaskId is not { } taskId)
        {
            throw new InvalidOperationException("Select a Task before requesting blocker diagnostics.");
        }

        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        var taskView = await tasks.ReadLocalInWorkspaceAsync(workspace.State.Root ?? "", location.ProjectStateId,
            context.Project, cancellationToken).ConfigureAwait(false);
        var overview = taskView.Tasks.FirstOrDefault(item => item.Task.Id == taskId)
            ?? throw new InvalidOperationException($"Task &{taskId} was not found.");

        var builder = new StringBuilder();
        builder.AppendLine(CultureInfo.InvariantCulture, $"### Task &{taskId} Blocker Check")
            .AppendLine(CultureInfo.InvariantCulture, $"- **Title**: {overview.Task.Current.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"- **Status**: {overview.Status}{(overview.IsRunning ? " (running)" : "")}");
        if (!string.IsNullOrWhiteSpace(overview.Blocker))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"- **Blocker**: {overview.Blocker}");
        }
        else
        {
            builder.AppendLine("- **Blocker**: None reported.");
        }

        var latestRevision = overview.Task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
        var latestStage = latestRevision is { Stages.Count: > 0, } ? latestRevision.Stages[^1] : null;
        if (latestStage is not null)
        {
            var latestAttempt = latestStage.Attempts.Count > 0 ? latestStage.Attempts[^1] : null;
            var stageState = latestAttempt?.State.ToString() ?? "Pending";
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- **Latest stage**: {latestStage.Kind} — {stageState}");
            if (!string.IsNullOrWhiteSpace(latestAttempt?.Summary))
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"- **Stage summary**: {latestAttempt.Summary}");
            }
        }

        var pending = claim.Data.Proposals
            .Where(item => item.Decision.Context == context && item.Decision.RequiresAttention())
            .Select(item => item.Decision)
            .ToArray();
        AppendPendingDecisionsSection(builder, pending);
        return builder.ToString().TrimEnd();
    }

    private async Task<string> BuildSetupAuditDigestAsync(ChatContext context, CancellationToken cancellationToken)
    {
        var evidence = await CaptureLocalAsync(context, ScopeInput.Empty, cancellationToken).ConfigureAwait(false);
        var setup = evidence.Project.Setup;
        var builder = new StringBuilder();
        builder.AppendLine("### Setup Audit");
        if (setup is null)
        {
            builder.AppendLine("- No `.devagents/setup.json` observation is available for this branch.");
            return builder.ToString().TrimEnd();
        }

        builder.AppendLine(CultureInfo.InvariantCulture,
                $"- **Branch**: `{setup.Branch}` (saved config: {(setup.HasSavedConfiguration ? "yes" : "no")})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Verification script**: {(string.IsNullOrWhiteSpace(setup.VerificationScriptPath) ? "Not configured" : $"`{setup.VerificationScriptPath}` ({(setup.VerificationScriptPresent ? "present" : "missing")})")}")
            .AppendLine("- **Context categories**:");
        foreach (var category in setup.Categories)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"  - {category.Category}: {category.Matches.Count} matched file(s)");
        }

        return builder.ToString().TrimEnd();
    }

    private async Task<string> BuildScopeSettingsAuditDigestAsync(WorkspaceSettingsScope settingsScope,
        CancellationToken cancellationToken)
    {
        var settings = await workspace.ReadScopeSettingsAsync(settingsScope, cancellationToken).ConfigureAwait(false);
        var overrides = settings.Overrides;
        var effective = settings.Effective;
        var connectionState = "None";
        if (overrides.ConnectionId is not null)
        {
            connectionState = "Overridden";
        }
        else if (effective.ConnectionId is not null)
        {
            connectionState = "Inherited";
        }

        var builder = new StringBuilder();
        builder.AppendLine("### Settings Audit")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Issue sync interval**: {effective.IssueSyncIntervalSeconds}s ({(overrides.IssueSyncIntervalSeconds is not null ? "Overridden" : "Inherited")})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Default issue query**: `{effective.DefaultIssueQuery}` ({(overrides.DefaultIssueQuery is not null ? "Overridden" : "Inherited")})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Default delivery mode**: {effective.DefaultDeliveryMode} ({(overrides.DefaultDeliveryMode is not null ? "Overridden" : "Inherited")})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Output language**: {effective.OutputLanguage} ({(overrides.OutputLanguage is not null ? "Overridden" : "Inherited")})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Connection**: {connectionState}")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **Agent role overrides**: {overrides.AgentAssignments?.Count ?? 0}");
        return builder.ToString().TrimEnd();
    }

    private static void AppendActivitySection(StringBuilder builder, AgentActivityMessage[] events)
    {
        builder.AppendLine()
            .AppendLine("**Recent Agent Activity**");
        if (events.Length == 0)
        {
            builder.AppendLine("- No recent activity recorded.");
            return;
        }

        foreach (var item in events)
        {
            var refLabel = FormatActivityTargetReference(item.Target);
            var subject = string.IsNullOrWhiteSpace(item.SubjectTitle) ? "" : $": {item.SubjectTitle}";
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- [{item.Timestamp.ToLocalTime():t}] {item.AgentRole} — {item.EventKind}{refLabel}{subject}");
        }
    }

    private static string FormatActivityTargetReference(AgentActivityTarget target)
    {
        if (target.ObjectKind is not { } kind || target.ObjectId is not { } id)
        {
            return "";
        }

        return kind switch
        {
            ProjectObjectKind.Issue => string.Create(CultureInfo.InvariantCulture, $" (#{id})"),
            ProjectObjectKind.Task => string.Create(CultureInfo.InvariantCulture, $" (&{id})"),
            ProjectObjectKind.Review => string.Create(CultureInfo.InvariantCulture, $" (!{id})"),
            _ => "",
        };
    }

    private static void AppendTasksSection(StringBuilder builder, IReadOnlyList<TaskOverview> taskList,
        IReadOnlyList<TaskPreparation> preparations)
    {
        builder.AppendLine()
            .AppendLine("**Local Tasks**");
        if (taskList.Count == 0 && preparations.Count == 0)
        {
            builder.AppendLine("- No Tasks or Preparations in this Project.");
            return;
        }

        var attention = taskList
            .Where(item => item.IsRunning || item.Status is PreparedTaskStatus.Paused or PreparedTaskStatus.Blocked
                or PreparedTaskStatus.NeedsConfirmation or PreparedTaskStatus.Ready or PreparedTaskStatus.Backlog)
            .OrderByDescending(item => item.IsRunning || item.Status is PreparedTaskStatus.Paused or PreparedTaskStatus.Blocked
                or PreparedTaskStatus.NeedsConfirmation)
            .Take(8)
            .ToArray();
        builder.AppendLine(CultureInfo.InvariantCulture,
            $"- Total: {taskList.Count} Task(s), {preparations.Count} Preparation(s).");
        foreach (var item in attention)
        {
            var blocker = string.IsNullOrWhiteSpace(item.Blocker) ? "" : $" — {item.Blocker}";
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- &{item.Task.Id} [{item.Status}] {item.Task.Current.Title}{blocker}");
        }
    }

    private static void AppendPendingDecisionsSection(StringBuilder builder, IReadOnlyList<ChatDecision> pending)
    {
        builder.AppendLine()
            .AppendLine("**Pending Approvals**");
        if (pending.Count == 0)
        {
            builder.AppendLine("- None.");
            return;
        }

        foreach (var decision in pending.Take(6))
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- [{decision.Kind} / {decision.State}] {decision.Title}");
        }
    }

    private bool MatchesActivityScope(AggregateChatScope scope, AgentActivityTarget target)
    {
        if (scope.WorkspacePath is not null
            && !WorkspacePaths.SamePath(scope.WorkspacePath, workspace.State.Root ?? ""))
        {
            return false;
        }

        if (scope.GroupPath is null)
        {
            return true;
        }

        var server = RepositoryIdentity.ServerLabel(target.Project.Provider, target.Project.ApiBaseUri);
        return target.Project.Provider == scope.Provider
            && string.Equals(server, scope.Server, StringComparison.OrdinalIgnoreCase)
            && target.ProjectName.StartsWith(scope.GroupPath + "/", StringComparison.OrdinalIgnoreCase);
    }

    private ChatModeSwitchSuggestion? FilterProjectModeSwitch(ChatContext context, ChatModeId currentMode,
        ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null || suggestion.TargetMode == currentMode || suggestion.TargetMode == ChatModeId.Ask
            || !_modes.IsAllowed(context, suggestion.TargetMode))
        {
            return null;
        }

        return suggestion;
    }

    private ChatModeSwitchSuggestion? FilterAggregateModeSwitch(AggregateChatScope scope, ChatModeId currentMode,
        ChatModeSwitchSuggestion? suggestion)
    {
        if (suggestion is null || suggestion.TargetMode == currentMode || suggestion.TargetMode == ChatModeId.Ask
            || !_modes.IsAllowed(scope, suggestion.TargetMode))
        {
            return null;
        }

        return suggestion;
    }

    private static string CanonicalDirectiveForMode(ChatModeId mode)
    {
        return mode switch
        {
            ChatModeId.RecentDigest => "Summarize recent activity, tasks, and pending decisions.",
            ChatModeId.BacklogTriage => "Triage open Issues and Tasks in this scope.",
            ChatModeId.AnalyzeIssueDefinition => "Analyze this Issue Definition for completeness and open questions.",
            ChatModeId.ExplainBlockers => "Explain current Task blockers, stage status, and next steps.",
            ChatModeId.SummarizeFindings => "Summarize review status and key findings.",
            ChatModeId.AuditSetup => "Audit `.devagents/setup.json` context categories and verification readiness.",
            ChatModeId.AuditSettings => "Audit inherited and overridden settings for this scope.",
            _ => "Discuss current scope.",
        };
    }
}