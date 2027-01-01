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

using Microsoft.Extensions.Logging;

namespace DevAgents.Application.Chat;

internal sealed partial class ChatService
{
#pragma warning disable RCS1231 // Async methods cannot take in parameters.
    public async Task<ChatSnapshot> AddDeliveryFeedbackAsync(
        ChatContext context, Guid requestId, string text, CancellationToken cancellationToken,
        IReadOnlyList<ChatImage>? images = null, int imageOffset = 0, Guid? feedbackId = null)
#pragma warning restore RCS1231
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        if (context.TaskId is not { } taskId)
        {
            throw new InvalidOperationException("Select a Task to add delivery feedback.");
        }

        var location = TaskPreparationService.ProjectLocation(workspace.State, context.Project);
        var chat = await ClaimProjectAsync(context.Project, cancellationToken).ConfigureAwait(false);
        await using (chat.ConfigureAwait(false))
        {
            await workspace.CheckChatTextAsync(context, text, cancellationToken).ConfigureAwait(false);
            var claim = await taskStore.BeginUnitOfWorkAsync(
                location.ProjectStateId, context.Project, location.Checkout, cancellationToken).ConfigureAwait(false);
            await using var lifetime = claim.ConfigureAwait(false);
            var task = claim.Data.Tasks.Single(item => item.Id == taskId);
            if (task.IsArchived || task.Delivery is not { DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, } delivery
                || delivery.ApprovalRequestId != requestId || delivery.ApprovalDefinitionRevision != task.Current.Revision)
            {
                throw new InvalidOperationException("Refresh Delivery before adding feedback to this version.");
            }

            // The Task and Chat have separate journals. A retry repairs an interrupted write without duplicating the note.
            var id = feedbackId ?? Guid.NewGuid();
            if (delivery.FeedbackIds?.Contains(id) != true)
            {
                var next = QueueDeliveryFeedback(context, delivery, id, text.Trim(), images, imageOffset);
                await TaskWorkflowStateStore.CommitTaskAsync(claim, task with { Delivery = next, }, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!chat.Data.Messages.Any(item => item.Context == context && item.Message.Id == id))
            {
                var owner = Message("Owner", text.Trim()) with { Id = id, };
                await AppendAsync(chat, context, owner, cancellationToken).ConfigureAwait(false);
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private TaskDeliveryRecord QueueDeliveryFeedback(ChatContext context, TaskDeliveryRecord delivery, in Guid id,
        string text, IReadOnlyList<ChatImage>? images, int imageOffset)
    {
        var attachments = delivery.FeedbackImages;
        if (images is { Count: > 0, })
        {
            if ((attachments?.Count ?? 0) != imageOffset)
            {
                throw new InvalidOperationException("Feedback images changed. Refresh Delivery before adding annotations.");
            }

            if (agents.PreviewExecutor(workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Developer))
                .Runtime is { } runtime && runtime != RuntimeKind.Codex)
            {
                throw new InvalidOperationException("Choose a vision-capable Codex Developer or remove the images.");
            }

            if (images.Count + imageOffset > 16
                || images.Sum(item => (long)item.Content.Length) + (attachments?.Sum(item => item.Content.Length) ?? 0)
                    > 2 * ChatImage.MAX_BYTES)
            {
                throw new InvalidOperationException("Use up to 16 images totaling 20 MB per delivery decision.");
            }

            attachments = [.. attachments ?? [], .. images,];
        }

        return delivery with
        {
            PendingFeedback = string.IsNullOrEmpty(delivery.PendingFeedback) ? text : delivery.PendingFeedback + "\n\n" + text,
            FeedbackImages = attachments,
            FeedbackIds = [.. delivery.FeedbackIds ?? [], id,],
            FeedbackNotes = [.. delivery.QueuedNotes, new(id, text, images?.Count ?? 0),],
        };
    }

    public Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
        int? expectedRevision, CancellationToken cancellationToken, string? targetBranch = null, IReadOnlyList<ChatImage>? images = null)
    {
        return StreamAsync(context, mode, text, proposalId, expectedRevision, null, cancellationToken, targetBranch, images);
    }

    public async Task<ChatSnapshot> StreamAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
        int? expectedRevision, IProgress<string>? preview, CancellationToken cancellationToken,
        string? targetBranch = null, IReadOnlyList<ChatImage>? images = null)
    {
        context = await CanonicalScopeAsync(context, cancellationToken).ConfigureAwait(false);
        if (!Enum.IsDefined(mode) || !_modes.IsAllowed(context, mode))
        {
            throw new InvalidOperationException($"Chat mode {mode} is not available in this scope.");
        }

        if (images is { Count: > 0, } && mode is not (ChatModeId.Ask or ChatModeId.BacklogTriage or ChatModeId.SummarizeFindings))
        {
            throw new InvalidOperationException("Switch to Ask to send images with your message.");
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
                await ProcessModeAsync(claim, context, owner, mode, trimmed, prior, targetBranch, images, cancellationToken, preview)
                    .ConfigureAwait(false);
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
                var reason = DescribeFailure(exception, mode, images is { Count: > 0, });
                await AppendAsync(claim, context, Message("Harness", reason,
                        actionEvent: new(ChatEventKind.Failure, reason), modeId: mode),
                    CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException(reason);
            }
        }

        InvalidateActiveSessionCache(context.Project);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task ProcessModeAsync(IChatProjectClaim claim, ChatContext context, ChatMessage owner, ChatModeId mode,
        string? customText, ChatProposal? prior, string? targetBranch, IReadOnlyList<ChatImage>? images,
        CancellationToken cancellationToken, IProgress<string>? preview)
    {
        if (prior?.Decision.Kind == ChatDecisionKind.PublishIssue)
        {
            await PrepareIssueAsync(claim, context, owner, prior, cancellationToken, targetBranch).ConfigureAwait(false);
            return;
        }

        if (prior?.Decision.Kind == ChatDecisionKind.ReviseTask)
        {
            await PrepareTaskAsync(claim, context, owner, prior, cancellationToken).ConfigureAwait(false);
            return;
        }

        switch (mode)
        {
            case ChatModeId.RecentDigest:
                var recentDigest = await BuildProjectRecentDigestAsync(claim, context, cancellationToken).ConfigureAwait(false);
                await HandleDeterministicDigestAsync(claim, context, mode, recentDigest, customText,
                    "Deterministic recent digest", cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.ExplainBlockers:
                var (blockerDigest, taskStatus) = await BuildTaskBlockersDigestAsync(claim, context, cancellationToken)
                    .ConfigureAwait(false);
                var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
                var canSuggestRevise = customText is null
                    && taskStatus is not (PreparedTaskStatus.Done or PreparedTaskStatus.Cancelled)
                    && _modes.IsAllowed(context, ChatModeId.ReviseTask);
                var suggestion = canSuggestRevise
                    ? FilterModeSwitch(mode, new(ChatModeId.ReviseTask, copy.ReviseTaskSuggestionReason, null), isAllowed: true)
                    : null;
                await HandleDeterministicDigestAsync(claim, context, mode, blockerDigest, customText,
                    "Deterministic Task blocker summary", cancellationToken, suggestion).ConfigureAwait(false);
                break;

            case ChatModeId.AuditSetup:
                var setupDigest = await BuildSetupAuditDigestAsync(context, cancellationToken).ConfigureAwait(false);
                await HandleDeterministicDigestAsync(claim, context, mode, setupDigest, customText,
                    "Deterministic Setup audit", cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.AuditSettings:
                var settingsScope = ResolveProjectSettingsScope(context.Project);
                var settingsDigest = await BuildScopeSettingsAuditDigestAsync(settingsScope, cancellationToken)
                    .ConfigureAwait(false);
                await HandleDeterministicDigestAsync(claim, context, mode, settingsDigest, customText,
                    "Deterministic Settings audit", cancellationToken).ConfigureAwait(false);
                break;

            case ChatModeId.DraftIssue:
            case ChatModeId.FollowUpIssue:
                await PrepareIssueAsync(claim, context, owner, prior, cancellationToken, targetBranch).ConfigureAwait(false);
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

            case ChatModeId.AuditBranch:
                await AuditBranchAsync(claim, context, owner, customText, targetBranch, cancellationToken).ConfigureAwait(false);
                break;

            default:
                await DiscussWithModeAsync(claim, context, owner.Text, mode, extraDirective: null, cancellationToken, images, preview)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async Task HandleDeterministicDigestAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatModeId mode,
        string digest,
        string? customText,
        string aiContextHeading,
        CancellationToken cancellationToken,
        ChatModeSwitchSuggestion? suggestion = null)
    {
        await workspace.CheckChatTextAsync(context, digest, cancellationToken).ConfigureAwait(false);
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
            $"{aiContextHeading}:\n{digest}", cancellationToken).ConfigureAwait(false);
    }

    private async Task DiscussWithModeAsync(IChatProjectClaim claim, ChatContext context, string ownerText, ChatModeId mode,
        string? extraDirective, CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null,
        IProgress<string>? preview = null)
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
        var visibleMessages = claim.Data.Conversation(context);
        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Chat);
        var objectKind = "Project";
        if (context.TaskId is not null)
        {
            objectKind = "Task";
        }
        else if (context.IssueId is not null)
        {
            objectKind = "Issue";
        }

        var stream = new ChatReplyPreview(preview,
            text => workspace.ReadSafePreviewAsync(context, text, cancellationToken));
        await using var previewLifetime = stream.ConfigureAwait(false);
        var result = await agents.AnalyzeChatAsync(evidence.Project.Directory, prompt, ChatReplySchema.CreateSchema(),
            roleAssignment, ResolveResumeSession(visibleMessages), cancellationToken,
            diagnosticContext: new Diagnostics.AgentDiagnosticContext(
                Source: "Chat",
                ProjectName: context.Project.ToString(),
                ObjectKind: objectKind,
                ObjectId: context.TaskId ?? context.IssueId,
                Stage: "Chat",
                Role: nameof(AgentRole.Chat)),
            images: images, progress: preview is null ? null : stream).ConfigureAwait(false);
        try
        {
            if (result.GetCompleteResponse() is not { } response)
            {
                if (logger?.IsEnabled(LogLevel.Warning) == true)
                {
                    var statusText = result.Status.ToString();
                    LogChatReplyIncomplete(logger, objectKind, context.TaskId ?? context.IssueId ?? 0, statusText);
                }

                throw new InvalidOperationException("The interactive runtime did not return a complete response.");
            }

            if (logger is not null)
            {
                LogChatReplyCompleted(logger, objectKind, context.TaskId ?? context.IssueId ?? 0, result.RunId ?? "-");
            }

            var (replyText, questions, suggestedSwitch) = ChatReplyParser.ParseDetailed(response);
            var validSwitch = FilterModeSwitch(mode, suggestedSwitch,
                suggestedSwitch is not null && _modes.IsAllowed(context, suggestedSwitch.TargetMode));
            await workspace.CheckChatTextAsync(context, replyText, cancellationToken).ConfigureAwait(false);
            await AppendAsync(claim, context, Message("Agent", replyText, result.RunId, questions,
                modeId: mode, suggestedModeSwitch: validSwitch, runtime: result.Runtime, modelId: result.ModelId,
                reasoningEffort: result.ReasoningEffort, tokenUsage: result.TokenUsage, sessionId: result.SessionId,
                profileDirectory: result.ProfileDirectory),
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            var persisted = AgentSessionRef.FromMessages(visibleMessages, evidence.Project.Directory).ToHashSet();
            await ArchiveIfUnpersistedAsync(result, persisted, evidence.Project.Directory).ConfigureAwait(false);
            throw;
        }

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

        var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
        var builder = new StringBuilder();
        builder.AppendLine(copy.RecentDigestTitle);
        AppendActivitySection(builder, recentEvents, copy);
        AppendTasksSection(builder, taskView.Tasks, taskView.Preparations, copy);
        AppendPendingDecisionsSection(builder, pendingDecisions, copy);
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

        var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
        var builder = new StringBuilder();
        builder.AppendLine(copy.RecentDigestTitle);
        AppendActivitySection(builder, recentEvents, copy);

        var attentionTasks = previews
            .Where(preview => preview is not null)
            .SelectMany(preview => preview!.Projects)
            .Where(project => MatchesGroup(scope, project.Project.Registration))
            .SelectMany(project => project.Tasks.Select(task => (Project: project.Project.Registration.LastKnownFullName, Task: task)))
            .ToArray();

        if (attentionTasks.Length > 0)
        {
            builder.AppendLine()
                .AppendLine(copy.ObservedTasksHeading);
            foreach (var entry in attentionTasks.Take(10))
            {
                builder.AppendLine(CultureInfo.InvariantCulture,
                    $"- {entry.Project} {entry.Task.Reference}: {entry.Task.Current.Title}");
            }
        }

        AppendPendingDecisionsSection(builder, pendingDecisions, copy);
        return builder.ToString().TrimEnd();
    }

    private async Task<(string Digest, PreparedTaskStatus Status)> BuildTaskBlockersDigestAsync(
        IChatProjectClaim claim, ChatContext context, CancellationToken cancellationToken)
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

        var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
        var builder = new StringBuilder();
        builder.AppendLine(CultureInfo.InvariantCulture, $"### Task &{taskId} {copy.BlockerCheckSuffix}")
            .AppendLine(CultureInfo.InvariantCulture, $"- **{copy.TitleLabel}**: {overview.Task.Current.Title}")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.StatusLabel}**: {overview.Status}{(overview.IsRunning ? copy.RunningSuffix : "")}");
        if (!string.IsNullOrWhiteSpace(overview.Blocker))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"- **{copy.BlockerLabel}**: {overview.Blocker}");
        }
        else
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"- **{copy.BlockerLabel}**: {copy.NoBlockerReported}");
        }

        var latestRevision = overview.Task.WorkflowRevisions is { Count: > 0, } revisions ? revisions[^1] : null;
        var latestStage = latestRevision is { Stages.Count: > 0, } ? latestRevision.Stages[^1] : null;
        if (latestStage is not null)
        {
            var latestAttempt = latestStage.Attempts.Count > 0 ? latestStage.Attempts[^1] : null;
            var stageState = latestAttempt?.State.ToString() ?? copy.PendingStateLabel;
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.LatestStageLabel}**: {latestStage.Kind} — {stageState}");
            if (!string.IsNullOrWhiteSpace(latestAttempt?.Summary))
            {
                builder.AppendLine(CultureInfo.InvariantCulture, $"- **{copy.StageSummaryLabel}**: {latestAttempt.Summary}");
            }
        }

        var pending = claim.Data.Proposals
            .Where(item => item.Decision.Context == context && item.Decision.RequiresAttention())
            .Select(item => item.Decision)
            .ToArray();
        AppendPendingDecisionsSection(builder, pending, copy);
        return (builder.ToString().TrimEnd(), overview.Status);
    }

    private async Task<string> BuildSetupAuditDigestAsync(ChatContext context, CancellationToken cancellationToken)
    {
        var evidence = await CaptureLocalAsync(context, ScopeInput.Empty, cancellationToken).ConfigureAwait(false);
        var setup = evidence.Project.Setup;
        var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
        var builder = new StringBuilder();
        builder.AppendLine(copy.SetupAuditTitle);
        if (setup is null)
        {
            builder.AppendLine(copy.NoSetupAvailable);
            return builder.ToString().TrimEnd();
        }

        var savedLabel = setup.HasSavedConfiguration ? copy.YesLabel : copy.NoLabel;
        var scriptLabel = string.IsNullOrWhiteSpace(setup.VerificationScriptPath)
            ? copy.NotConfiguredLabel
            : $"`{setup.VerificationScriptPath}` ({(setup.VerificationScriptPresent ? copy.PresentLabel : copy.MissingLabel)})";
        builder.AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.BranchLabel}**: `{setup.Branch}` ({copy.SavedConfigLabel}: {savedLabel})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.VerificationScriptLabel}**: {scriptLabel}")
            .AppendLine(CultureInfo.InvariantCulture, $"- **{copy.ContextCategoriesLabel}**:");
        foreach (var category in setup.Categories)
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"  - {category.Category}: {category.Matches.Count} {copy.MatchedFilesSuffix}");
        }

        return builder.ToString().TrimEnd();
    }

    private async Task<string> BuildScopeSettingsAuditDigestAsync(WorkspaceSettingsScope settingsScope,
        CancellationToken cancellationToken)
    {
        var settings = await workspace.ReadScopeSettingsAsync(settingsScope, cancellationToken).ConfigureAwait(false);
        var overrides = settings.Overrides;
        var effective = settings.Effective;
        var copy = ChatDigestCopy.ForCulture(appearance?.State.ResolvedCulture);
        var connectionState = copy.NoneLabel.TrimEnd('.', '。');
        if (overrides.ConnectionId is not null)
        {
            connectionState = copy.OverriddenLabel;
        }
        else if (effective.ConnectionId is not null)
        {
            connectionState = copy.InheritedLabel;
        }

        var builder = new StringBuilder();
        builder.AppendLine(copy.SettingsAuditTitle)
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.IssueSyncIntervalLabel}**: {effective.IssueSyncIntervalSeconds}s ({(overrides.IssueSyncIntervalSeconds is not null ? copy.OverriddenLabel : copy.InheritedLabel)})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.DefaultIssueQueryLabel}**: `{effective.DefaultIssueQuery}` ({(overrides.DefaultIssueQuery is not null ? copy.OverriddenLabel : copy.InheritedLabel)})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.DefaultDeliveryModeLabel}**: {effective.DefaultDeliveryMode} ({(overrides.DefaultDeliveryMode is not null ? copy.OverriddenLabel : copy.InheritedLabel)})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.OutputLanguageLabel}**: {effective.OutputLanguage} ({(overrides.OutputLanguage is not null ? copy.OverriddenLabel : copy.InheritedLabel)})")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.ConnectionLabel}**: {connectionState}")
            .AppendLine(CultureInfo.InvariantCulture,
                $"- **{copy.AgentRoleOverridesLabel}**: {overrides.AgentAssignments?.Count ?? 0}");
        return builder.ToString().TrimEnd();
    }

    private static void AppendActivitySection(StringBuilder builder, AgentActivityMessage[] events, ChatDigestCopy copy)
    {
        builder.AppendLine()
            .AppendLine(copy.RecentActivityHeading);
        if (events.Length == 0)
        {
            builder.AppendLine(copy.NoRecentActivity);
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
        IReadOnlyList<TaskPreparation> preparations, ChatDigestCopy copy)
    {
        builder.AppendLine()
            .AppendLine(copy.LocalTasksHeading);
        if (taskList.Count == 0 && preparations.Count == 0)
        {
            builder.AppendLine(copy.NoTasksOrPreparations);
            return;
        }

        var attention = taskList
            .Where(item => item.IsRunning || item.Status is PreparedTaskStatus.Paused or PreparedTaskStatus.Blocked
                or PreparedTaskStatus.NeedsConfirmation or PreparedTaskStatus.Ready or PreparedTaskStatus.Backlog)
            .OrderByDescending(item => item.IsRunning || item.Status is PreparedTaskStatus.Paused or PreparedTaskStatus.Blocked
                or PreparedTaskStatus.NeedsConfirmation)
            .Take(8)
            .ToArray();
        builder.AppendLine(copy.FormatTaskTotals(taskList.Count, preparations.Count));
        foreach (var item in attention)
        {
            var blocker = string.IsNullOrWhiteSpace(item.Blocker) ? "" : $" — {item.Blocker}";
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- &{item.Task.Id} [{item.Status}] {item.Task.Current.Title}{blocker}");
        }
    }

    private static void AppendPendingDecisionsSection(StringBuilder builder, IReadOnlyList<ChatDecision> pending, ChatDigestCopy copy)
    {
        builder.AppendLine()
            .AppendLine(copy.PendingApprovalsHeading);
        if (pending.Count == 0)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"- {copy.NoneLabel}");
            return;
        }

        foreach (var decision in pending.Take(6))
        {
            builder.AppendLine(CultureInfo.InvariantCulture,
                $"- [{decision.Kind} / {decision.State}] {decision.Title}");
        }
    }

    private static (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) ResolveResumeSession(
        IReadOnlyList<ChatMessage> visibleMessages)
    {
        for (var i = visibleMessages.Count - 1; i >= 0; i--)
        {
            var msg = visibleMessages[i];
            if (msg.Runtime is { } runtime && !string.IsNullOrWhiteSpace(msg.SessionId))
            {
                return (msg.SessionId.Trim(), runtime, msg.ProfileDirectory);
            }
        }

        return (null, null, null);
    }

    private WorkspaceSettingsScope ResolveProjectSettingsScope(RepositoryIdentity project)
    {
        var registration = workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)?.Registration;
        return registration is not null
            ? WorkspaceScopeSettingsCoordinator.ProjectScope(workspace.State.Root, registration)
            : new(workspace.State.Root, ProjectIdentity: project);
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

    private static ChatModeSwitchSuggestion? FilterModeSwitch(
        ChatModeId currentMode, ChatModeSwitchSuggestion? suggestion, bool isAllowed)
    {
        if (suggestion is null || suggestion.TargetMode == currentMode || suggestion.TargetMode == ChatModeId.Ask || !isAllowed)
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
            ChatModeId.AuditBranch => "Audit this branch for technical issues and plan candidate Issues.",
            _ => "Discuss current scope.",
        };
    }
}