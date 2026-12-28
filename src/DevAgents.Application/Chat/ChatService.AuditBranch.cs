// -----------------------------------------------------------------------
// <copyright file="ChatService.AuditBranch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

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
    private async Task AuditBranchAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatMessage owner,
        string? customText,
        string? explicitBranch,
        CancellationToken cancellationToken)
    {
        var visibleMessages = claim.Data.Conversation(context);
        var latestPlan = visibleMessages
            .LastOrDefault(msg => msg.ModeId == ChatModeId.AuditBranch && msg.AuditPlan is not null)
            ?.AuditPlan;

        var requestedBranch = await ResolveAuditBranchAsync(
                context.Project, explicitBranch, customText, latestPlan?.Branch, cancellationToken)
            .ConfigureAwait(false);

        var scopeInput = string.IsNullOrWhiteSpace(requestedBranch)
            ? ScopeInput.Empty
            : new ScopeInput(requestedBranch, [], "");
        var evidence = await CaptureAsync(context, scopeInput, cancellationToken).ConfigureAwait(false);
        var effectiveBranch = evidence.Project.Branch;
        var effectiveRevision = evidence.Project.TargetRevision ?? "";
        var shortSha = effectiveRevision.Length > 7 ? effectiveRevision[..7] : effectiveRevision;

        var activePlan = latestPlan is not null
            && string.Equals(latestPlan.Branch, effectiveBranch, StringComparison.Ordinal)
            ? latestPlan
            : null;

        PlanningCheckout? planningCheckout = null;
        if (!string.IsNullOrWhiteSpace(effectiveRevision))
        {
            planningCheckout = await workspace.OpenChatPlanningCheckoutAsync(
                    evidence.Project.Directory, effectiveRevision, cancellationToken)
                .ConfigureAwait(false);
        }

        try
        {
            var analysisDirectory = planningCheckout?.Directory ?? evidence.Project.Directory;
            var openIssues = evidence.Project.Issues.Where(issue => issue.IsOpen).ToArray();
            var validOpenNumbers = openIssues.Select(issue => issue.Number).ToHashSet();
            var openIssuesText = openIssues.Length == 0
                ? "None."
                : string.Join('\n', openIssues.Select(issue =>
                    FormattableString.Invariant($"#{issue.Number}: {issue.Title}")));

            if (activePlan is not null
                && TryResolveQuestionSelection(activePlan, customText, out var selectedFromCard, out var designGuidance))
            {
                _ = await MaterializeAuditProposalsAsync(
                        claim,
                        context,
                        owner,
                        evidence,
                        effectiveBranch,
                        shortSha,
                        analysisDirectory,
                        openIssuesText,
                        selectedFromCard,
                        ResolveResumeSession(visibleMessages),
                        AgentSessionRef.FromMessages(visibleMessages, evidence.Project.Directory).ToHashSet(),
                        cancellationToken,
                        designGuidance)
                    .ConfigureAwait(false);
                return;
            }

            var persistedSessions = AgentSessionRef.FromMessages(visibleMessages, evidence.Project.Directory).ToHashSet();
            var history = RecentHistory(claim, context);
            var outputLanguage = ResolveChatLanguage();
            var prompt = BranchAuditPromptBuilder.BuildAuditPlanPrompt(
                context,
                effectiveBranch,
                shortSha,
                evidence.Text,
                openIssuesText,
                history,
                activePlan,
                outputLanguage,
                customText);
            await workspace.CheckChatTextAsync(context, prompt, cancellationToken).ConfigureAwait(false);

            var (resumeSessionId, resumeRuntime, resumeProfile) = ResolveResumeSession(visibleMessages);
            var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Chat);
            var result = await agents.AnalyzeAsync(
                    analysisDirectory,
                    prompt,
                    null,
                    BranchAuditSchemas.CreatePlanSchema(),
                    null,
                    cancellationToken,
                    usesInteractiveSlot: true,
                    roleAssignment: roleAssignment,
                    resumeSessionId: resumeSessionId,
                    resumeSessionRuntime: resumeRuntime,
                    resumeSessionProfileDirectory: resumeProfile)
                .ConfigureAwait(false);

            var resultPersisted = false;
            try
            {
                if (result.Status != AgentRunStatus.Completed || result.IsPartial || string.IsNullOrWhiteSpace(result.FinalResponse))
                {
                    throw new InvalidOperationException("The interactive runtime did not return a complete branch audit result.");
                }

                var parsed = BranchAuditParser.ParsePlan(result.FinalResponse, effectiveBranch, effectiveRevision, validOpenNumbers);
                if (parsed.MaterializeRequested)
                {
                    var selected = parsed.SelectedKeys
                        .Select(key => parsed.Plan.Candidates.FirstOrDefault(item =>
                            string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase)))
                        .Where(item => item is not null)
                        .Cast<BranchAuditCandidate>()
                        .ToArray();
                    if (selected.Length > 0)
                    {
                        var materializedSession = await MaterializeAuditProposalsAsync(
                                claim,
                                context,
                                owner,
                                evidence,
                                effectiveBranch,
                                shortSha,
                                analysisDirectory,
                                openIssuesText,
                                selected,
                                (result.SessionId ?? resumeSessionId,
                                    result.Runtime,
                                    result.ProfileDirectory ?? resumeProfile),
                                persistedSessions,
                                cancellationToken)
                            .ConfigureAwait(false);
                        if (materializedSession is { } savedRef
                            && AgentSessionRef.TryCreate(result, evidence.Project.Directory) is { } handoffRef
                            && savedRef == handoffRef)
                        {
                            resultPersisted = true;
                        }

                        return;
                    }
                }

                var replyMarkdown = BranchAuditParser.FormatPlanMarkdown(parsed.Plan, outputLanguage);
                var questions = BranchAuditParser.BuildSelectionQuestion(
                    parsed.Plan, parsed.FollowUpQuestion, outputLanguage, parsed.ClarifyingQuestions);
                await workspace.CheckChatTextAsync(context, replyMarkdown, cancellationToken).ConfigureAwait(false);

                await AppendAsync(
                        claim,
                        context,
                        Message(
                            "Agent",
                            replyMarkdown,
                            result.RunId,
                            questions,
                            modeId: ChatModeId.AuditBranch,
                            runtime: result.Runtime,
                            modelId: result.ModelId,
                            reasoningEffort: result.ReasoningEffort,
                            tokenUsage: result.TokenUsage,
                            sessionId: result.SessionId,
                            profileDirectory: result.ProfileDirectory,
                            auditPlan: parsed.Plan),
                        cancellationToken)
                    .ConfigureAwait(false);
                resultPersisted = true;

                await AgentActivityPublisher.TryPublishAsync(
                        activity,
                        AgentActivityRole.Architect,
                        AgentActivityEventKind.ChatReplyReceived,
                        AgentActivityAttention.Informational,
                        CreateChatTarget(context, openChat: true),
                        time,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                if (!resultPersisted)
                {
                    await ArchiveIfUnpersistedAsync(result, persistedSessions, evidence.Project.Directory)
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

    private async Task<AgentSessionRef?> MaterializeAuditProposalsAsync(
        IChatProjectClaim claim,
        ChatContext context,
        ChatMessage owner,
        CapturedEvidence evidence,
        string branch,
        string shortSha,
        string analysisDirectory,
        string openIssuesText,
        IReadOnlyList<BranchAuditCandidate> selectedCandidates,
        (string? SessionId, RuntimeKind? Runtime, string? ProfileDirectory) resumeSession,
        HashSet<AgentSessionRef> persistedSessions,
        CancellationToken cancellationToken,
        string? designGuidance = null)
    {
        if (context.Project.Provider is not (RepositoryPlatform.GitHub or RepositoryPlatform.GitLab))
        {
            await AppendAsync(
                    claim,
                    context,
                    Message(
                        "Harness",
                        "Native Issue publication currently requires a supported GitHub or GitLab Project. The audit plan remains available for reference.",
                        modeId: ChatModeId.AuditBranch),
                    cancellationToken)
                .ConfigureAwait(false);
            return null;
        }

        var scopeInput = new ScopeInput(branch, [], "");
        var authorEvidence = await CaptureAsync(context, scopeInput, cancellationToken, ProjectContextRole.IssueAuthor)
            .ConfigureAwait(false);
        var history = RecentHistory(claim, context);
        var outputLanguage = ResolveChatLanguage();
        var roleAssignment = ResolveIssueAuthorAssignment(context.Project);
        var inlinedTemplates = await BuildInlinedIssueTemplatesAsync(authorEvidence.Project, cancellationToken)
            .ConfigureAwait(false);
        var availableLabels = ResolveAvailableLabelNames(context.Project);
        var availableMilestones = ResolveAvailableMilestoneTitles(context.Project);
        await workspace.CheckChatTextAsync(context, authorEvidence.Text + "\n" + inlinedTemplates, cancellationToken)
            .ConfigureAwait(false);

        var (drafts, run) = await issueAuthor.DraftBatchAsync(
                authorEvidence.Project,
                context.Project.Provider,
                branch,
                shortSha,
                authorEvidence.Text,
                openIssuesText,
                selectedCandidates,
                history,
                outputLanguage,
                roleAssignment,
                resumeSession,
                analysisDirectory,
                new AgentDiagnosticContext(
                    Source: "Chat",
                    ProjectName: context.Project.ToString(),
                    ObjectKind: "Project",
                    ObjectId: null,
                    Stage: "AuditBranchDraft",
                    Role: nameof(AgentRole.IssueAuthor)),
                cancellationToken,
                inlinedTemplates,
                availableLabels,
                designGuidance,
                availableMilestones)
            .ConfigureAwait(false);

        var draftPersisted = false;
        try
        {
            var items = drafts.Select(draft =>
            {
                var candidate = selectedCandidates.FirstOrDefault(item =>
                    string.Equals(item.Key, draft.Key, StringComparison.OrdinalIgnoreCase));
                var objective = $"audit:{branch}:{draft.Key}:{candidate?.Title ?? draft.Title}";
                return new IssueMaterializationItem(objective, draft, Prior: null, TargetBranch: branch);
            }).ToArray();

            var goalMarkers = items.Select(item => IssuePublication.GoalMarker(item.Objective)).ToArray();
            var reusedEstimate = items.Where((item, index) =>
                    authorEvidence.Project.Issues.Any(issue => issue.Body?.Contains(goalMarkers[index], StringComparison.Ordinal) == true)
                    || (item.Draft.ExistingIssueNumber is { } existingNum
                        && authorEvidence.Project.Issues.Any(issue => issue.Number == existingNum)))
                .Count();
            var createdEstimate = items.Length - reusedEstimate;

            var isChinese = outputLanguage.CultureTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            var summary = isChinese
                ? string.Create(CultureInfo.InvariantCulture,
                    $"已基于 `{branch}` 生成 **{createdEstimate}** 条待确认 Issue 提案（另有 {reusedEstimate} 条复用已有 Issue）。请逐条点击 **Approve** 确认发布，或单独 **Reject / Revise**。")
                : string.Create(CultureInfo.InvariantCulture,
                    $"Prepared **{createdEstimate}** pending Issue proposal(s) from `{branch}` ({reusedEstimate} reused existing Issue). Review and click **Approve** individually for each Issue you want to publish.");

            await MaterializeIssueProposalsAsync(
                    claim,
                    context,
                    owner,
                    authorEvidence,
                    scopeInput,
                    items,
                    run,
                    ChatModeId.AuditBranch,
                    summary,
                    verifyStrictExistingIssue: false,
                    cancellationToken)
                .ConfigureAwait(false);
            draftPersisted = true;
            return AgentSessionRef.TryCreate(run, evidence.Project.Directory);
        }
        finally
        {
            if (!draftPersisted)
            {
                await ArchiveIfUnpersistedAsync(run, persistedSessions, evidence.Project.Directory)
                    .ConfigureAwait(false);
            }
        }
    }

    private Task ArchiveIfUnpersistedAsync(
        AgentRunResult? run,
        HashSet<AgentSessionRef> persistedSessions,
        string workingDirectory)
    {
        if (AgentSessionRef.TryCreate(run, workingDirectory) is not { } session || persistedSessions.Contains(session))
        {
            return Task.CompletedTask;
        }

        return agents.ArchiveSessionAsync(run, workingDirectory, CancellationToken.None);
    }

    private async Task<string?> ResolveAuditBranchAsync(
        RepositoryIdentity project,
        string? explicitBranch,
        string? customText,
        string? sessionBranch,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(explicitBranch))
        {
            return explicitBranch.Trim();
        }

        if (!string.IsNullOrWhiteSpace(customText))
        {
            var branches = await workspace.ListBranchesAsync(project, cancellationToken).ConfigureAwait(false);
            foreach (var branch in branches.OrderByDescending(name => name.Length))
            {
                if (MentionsBranch(customText, branch))
                {
                    return branch;
                }
            }
        }

        return string.IsNullOrWhiteSpace(sessionBranch) ? null : sessionBranch;
    }

    private static bool MentionsBranch(string text, string branch)
    {
        if (string.IsNullOrWhiteSpace(branch))
        {
            return false;
        }

        if (text.Contains($"`{branch}`", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var pattern = FormattableString.Invariant($@"(?:^|[\s,，:：""'([]){Regex.Escape(branch)}(?:$|[\s,，.。:：""')\]])");
        return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool TryResolveQuestionSelection(
        BranchAuditPlan plan,
        string? customText,
        out IReadOnlyList<BranchAuditCandidate> selected,
        out string? designGuidance)
    {
        selected = Array.Empty<BranchAuditCandidate>();
        designGuidance = null;
        if (string.IsNullOrWhiteSpace(customText))
        {
            return false;
        }

        var lines = customText.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            return false;
        }

        var resolved = new List<BranchAuditCandidate>();
        var guidanceLines = new List<string>();
        foreach (var rawLine in lines)
        {
            var isQuestionAnswerLine = rawLine.StartsWith("- ", StringComparison.Ordinal);
            var candidateLine = rawLine;
            if (isQuestionAnswerLine)
            {
                var separator = rawLine.IndexOf(": ", StringComparison.Ordinal);
                if (separator > 2 && separator < rawLine.Length - 2)
                {
                    var candidateBody = rawLine[(separator + 2)..].Trim();
                    if (AuditSelectionToken().IsMatch(candidateBody))
                    {
                        candidateLine = candidateBody;
                    }
                    else
                    {
                        guidanceLines.Add(rawLine);
                        continue;
                    }
                }
            }

            foreach (var part in AuditSelectionSplitRegex().Split(candidateLine))
            {
                var trimmed = part.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    continue;
                }

                var match = AuditSelectionToken().Match(trimmed);
                if (!match.Success)
                {
                    return false;
                }

                var key = match.Groups[1].Value;
                var candidate = plan.Candidates.FirstOrDefault(item =>
                    string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
                if (candidate is null)
                {
                    return false;
                }

                if (!resolved.Contains(candidate))
                {
                    resolved.Add(candidate);
                }
            }
        }

        if (resolved.Count == 0)
        {
            return false;
        }

        selected = resolved;
        designGuidance = guidanceLines.Count > 0 ? string.Join('\n', guidanceLines) : null;
        return true;
    }

    [GeneratedRegex(@"^(A[1-9][0-9]*):\s+.+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuditSelectionToken();

    [GeneratedRegex(@"(?:;|,\s*(?=A[1-9][0-9]*:))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuditSelectionSplitRegex();
}