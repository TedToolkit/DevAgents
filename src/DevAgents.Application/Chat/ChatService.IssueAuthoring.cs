// -----------------------------------------------------------------------
// <copyright file="ChatService.IssueAuthoring.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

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
    private const int MAX_INLINED_ISSUE_TEMPLATE_BYTES = 24_000;

    private const int MAX_INLINED_ISSUE_TEMPLATE_FILES = 8;

    private async Task PrepareIssueAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatMessage owner,
        ChatProposal? prior,
        CancellationToken cancellationToken,
        string? targetBranch = null)
    {
        if (context.Project.Provider is not (RepositoryPlatform.GitHub or RepositoryPlatform.GitLab))
        {
            throw new InvalidOperationException(
                "Native Issue publication currently requires a supported GitHub or GitLab Project.");
        }

        var scope = await ReadScopeAsync(context, cancellationToken).ConfigureAwait(false);
        var effectiveTargetBranch = !string.IsNullOrWhiteSpace(targetBranch)
            ? targetBranch.Trim()
            : prior?.TargetBranch;
        if (!string.IsNullOrWhiteSpace(effectiveTargetBranch) && string.IsNullOrWhiteSpace(scope.Branch))
        {
            scope = scope with { Branch = effectiveTargetBranch, };
        }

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
        var inlinedTemplates = await BuildInlinedIssueTemplatesAsync(evidence.Project, cancellationToken).ConfigureAwait(false);
        var availableLabels = ResolveAvailableLabelNames(context.Project);
        var availableMilestones = ResolveAvailableMilestoneTitles(context.Project);
        var sourceContextReference = ResolveSourceContextReference(context, owner.ModeId, evidence.Project.Issues);

        await workspace.CheckChatTextAsync(
                context,
                evidence.Text + "\n" + references + "\n" + history + "\n" + inlinedTemplates,
                cancellationToken)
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

        PlanningCheckout? planningCheckout = null;
        if (!string.IsNullOrWhiteSpace(evidence.Project.TargetRevision))
        {
            planningCheckout = await workspace.OpenChatPlanningCheckoutAsync(
                    evidence.Project.Directory, evidence.Project.TargetRevision, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            var analysisDirectory = planningCheckout?.Directory ?? evidence.Project.Directory;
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
                    analysisDirectory,
                    diagnosticContext,
                    cancellationToken,
                    inlinedTemplates,
                    availableLabels,
                    availableMilestones,
                    sourceContextReference)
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
                        [new IssueMaterializationItem(objective, draft, prior, TargetBranch: scope.Branch),],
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
        finally
        {
            if (planningCheckout is not null)
            {
                await planningCheckout.DisposeAsync().ConfigureAwait(false);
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
        Func<int, int, string>? summaryMessage,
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

        var availableLabelCatalog = ResolveAvailableLabels(context.Project);
        var availableMilestoneCatalog = ResolveAvailableMilestones(context.Project);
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
            var verifiedLabels = ResolveVerifiedLabels(item.Draft.Labels, availableLabelCatalog);
            var verifiedMilestone = ResolveVerifiedMilestone(item.Draft.Milestone, availableMilestoneCatalog);
            var decision = new ChatDecision(
                id,
                revision,
                context,
                ChatDecisionKind.PublishIssue,
                ChatDecisionState.Pending,
                title,
                body,
                Destination: current.Project.Destination,
                Labels: verifiedLabels,
                Milestone: verifiedMilestone);
            var proposal = new ChatProposal(
                decision,
                IssuePublication.PayloadDigest(title, body, verifiedLabels, verifiedMilestone),
                current.Digest,
                owner.Id,
                item.Objective,
                operation,
                title,
                body,
                RunId: run.RunId,
                TargetBranch: item.TargetBranch,
                IssueLabels: verifiedLabels,
                IssueMilestone: verifiedMilestone);
            await AddProposalAsync(claim, proposal, item.Prior, cancellationToken).ConfigureAwait(false);
            await PublishPendingProposalAsync(context, decision, AgentActivityRole.Architect, cancellationToken)
                .ConfigureAwait(false);
            createdCount++;
        }

        var messageText = summaryMessage?.Invoke(createdCount, reusedCount);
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

    private async Task<string> BuildInlinedIssueTemplatesAsync(
        ChatProjectContext project,
        CancellationToken cancellationToken)
    {
        var issuesCategory = project.Setup?.Categories
            .FirstOrDefault(item => item.Category == ProjectContextCategory.Issues);
        if (issuesCategory is null)
        {
            return "";
        }

        var sb = new StringBuilder();
        var prompt = ProjectContextMapBuilder.NormalizePrompt(issuesCategory.Prompt);
        if (prompt is not null)
        {
            sb.AppendLine("### Authoring Guidelines (Project Setup)")
                .AppendLine(prompt);
        }

        var paths = issuesCategory.Matches
            .Where(item => !item.IsBinary && !item.IsOversized && !string.IsNullOrWhiteSpace(item.Path))
            .Select(item => item.Path)
            .Distinct(StringComparer.Ordinal)
            .Take(MAX_INLINED_ISSUE_TEMPLATE_FILES)
            .ToArray();
        if (paths.Length > 0 && project.Setup is { RevisionAvailable: true, } setup
            && !string.IsNullOrWhiteSpace(setup.Revision))
        {
            var contents = await workspace.ReadChatProjectContextFilesAsync(
                    project.Directory,
                    setup.Revision,
                    paths,
                    MAX_INLINED_ISSUE_TEMPLATE_BYTES,
                    cancellationToken)
                .ConfigureAwait(false);
            foreach (var path in paths)
            {
                if (!contents.TryGetValue(path, out var text) || string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                if (sb.Length > 0)
                {
                    sb.AppendLine();
                }

                sb.AppendLine(System.Globalization.CultureInfo.InvariantCulture, $"--- {path} ---")
                    .AppendLine(text.TrimEnd());
            }
        }

        return sb.ToString().TrimEnd();
    }

    private IReadOnlyList<NativeLabel> ResolveAvailableLabels(RepositoryIdentity project)
    {
        return workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)
            ?.Issues.Choices.Labels ?? [];
    }

    private string[] ResolveAvailableLabelNames(RepositoryIdentity project)
    {
        return ResolveAvailableLabels(project)
            .Select(item => item.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string[]? ResolveVerifiedLabels(
        IReadOnlyList<string>? proposed,
        IReadOnlyList<NativeLabel> available)
    {
        if (proposed is not { Count: > 0, } || available.Count == 0)
        {
            return null;
        }

        var lookup = available
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .GroupBy(item => item.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Name.Trim(), StringComparer.OrdinalIgnoreCase);

        var resolved = new List<string>(5);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in proposed)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (lookup.TryGetValue(raw.Trim(), out var canonical) && seen.Add(canonical))
            {
                resolved.Add(canonical);
                if (resolved.Count >= 5)
                {
                    break;
                }
            }
        }

        return resolved.Count > 0 ? [.. resolved,] : null;
    }

    private NativeMilestone[] ResolveAvailableMilestones(RepositoryIdentity project)
    {
        return workspace.State.Projects
            .FirstOrDefault(item => item.Registration.Identity == project)
            ?.Issues.Choices.Milestones
            .Where(item => string.Equals(item.State, "open", StringComparison.OrdinalIgnoreCase))
            .ToArray() ?? Array.Empty<NativeMilestone>();
    }

    private string[] ResolveAvailableMilestoneTitles(RepositoryIdentity project)
    {
        return ResolveAvailableMilestones(project)
            .Select(item => item.Title)
            .Where(title => !string.IsNullOrWhiteSpace(title))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string? ResolveVerifiedMilestone(
        string? proposed,
        NativeMilestone[] available)
    {
        if (string.IsNullOrWhiteSpace(proposed) || available.Length == 0)
        {
            return null;
        }

        var trimmed = proposed.Trim();
        return available
            .FirstOrDefault(item => string.Equals(item.Title.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            ?.Title.Trim();
    }

    private static string? ResolveSourceContextReference(
        ChatContext context,
        ChatModeId? modeId,
        IReadOnlyList<NativeIssue> issues)
    {
        if (modeId != ChatModeId.FollowUpIssue
            && context.IssueId is null
            && context.TaskId is null
            && context.ReviewId is null)
        {
            return null;
        }

        if (context.IssueId is { } issueId)
        {
            var nativeNumber = issues.FirstOrDefault(item => item.Id == issueId || item.Number == issueId)?.Number ?? issueId;
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Issue #{nativeNumber}");
        }

        if (context.TaskId is { } taskId)
        {
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Task &{taskId}");
        }

        return context.ReviewId is { } reviewId
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Review !{reviewId}")
            : null;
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