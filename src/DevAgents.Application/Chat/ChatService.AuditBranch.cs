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

            if (activePlan is not null && TryResolveQuestionSelection(activePlan, customText, out var selectedFromCard))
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
                        cancellationToken)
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
                var questions = BranchAuditParser.BuildSelectionQuestion(parsed.Plan, parsed.FollowUpQuestion, outputLanguage);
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
        CancellationToken cancellationToken)
    {
        if (context.Project.Provider != RepositoryPlatform.GitHub && !_publicationOptions.SimulateIssuePublication)
        {
            await AppendAsync(
                    claim,
                    context,
                    Message(
                        "Harness",
                        "Native Issue publication currently requires a GitHub Project. The audit plan remains available for reference.",
                        modeId: ChatModeId.AuditBranch),
                    cancellationToken)
                .ConfigureAwait(false);
            return null;
        }

        var history = RecentHistory(claim, context);
        var draftPrompt = BranchAuditPromptBuilder.BuildIssueDraftsPrompt(
            evidence.Project.Destination,
            branch,
            shortSha,
            evidence.Text,
            openIssuesText,
            selectedCandidates,
            history);
        await workspace.CheckChatTextAsync(context, draftPrompt, cancellationToken).ConfigureAwait(false);

        var roleAssignment = workspace.ResolveEffectiveAgentAssignment(context.Project, AgentRole.Chat);
        var result = await agents.AnalyzeAsync(
                analysisDirectory,
                draftPrompt,
                null,
                BranchAuditSchemas.CreateDraftsSchema(),
                null,
                cancellationToken,
                usesInteractiveSlot: true,
                roleAssignment: roleAssignment,
                resumeSessionId: resumeSession.SessionId,
                resumeSessionRuntime: resumeSession.Runtime,
                resumeSessionProfileDirectory: resumeSession.ProfileDirectory)
            .ConfigureAwait(false);

        var draftPersisted = false;
        try
        {
            if (result.Status != AgentRunStatus.Completed || result.IsPartial || string.IsNullOrWhiteSpace(result.FinalResponse))
            {
                throw new InvalidOperationException("The runtime did not return complete Issue drafts.");
            }

            var drafts = BranchAuditParser.ParseDrafts(result.FinalResponse);
            foreach (var draft in drafts)
            {
                await workspace.CheckChatTextAsync(context, draft.Title + "\n" + draft.Body, cancellationToken)
                    .ConfigureAwait(false);
            }

            var current = await CaptureAsync(context, new ScopeInput(branch, [], ""), cancellationToken).ConfigureAwait(false);
            if (current.Digest != evidence.Digest)
            {
                throw new InvalidOperationException("The branch audit context changed while drafting Issue proposals. Retry the request.");
            }

            var createdCount = 0;
            var reusedCount = 0;
            foreach (var draft in drafts)
            {
                var candidate = selectedCandidates.FirstOrDefault(item =>
                    string.Equals(item.Key, draft.Key, StringComparison.OrdinalIgnoreCase));
                var objective = $"audit:{branch}:{draft.Key}:{candidate?.Title ?? draft.Title}";
                var id = Guid.NewGuid();
                const int revision = 1;
                var goalMarker = IssuePublication.GoalMarker(objective);
                var duplicate = current.Project.Issues.FirstOrDefault(issue =>
                        issue.Body?.Contains(goalMarker, StringComparison.Ordinal) == true)
                    ?? (draft.ExistingIssueNumber is { } existingNum
                        ? current.Project.Issues.SingleOrDefault(issue => issue.Number == existingNum)
                        : null);

                if (duplicate is not null)
                {
                    await AddReuseAsync(claim, context, current, objective, id, revision, owner.Id, null, duplicate,
                            result.RunId, cancellationToken)
                        .ConfigureAwait(false);
                    reusedCount++;
                    continue;
                }

                var operation = IssuePublication.OperationMarker(id, revision);
                var body = $"{draft.Body}\n\n{goalMarker}\n{operation}";
                var decision = new ChatDecision(
                    id,
                    revision,
                    context,
                    ChatDecisionKind.PublishIssue,
                    ChatDecisionState.Pending,
                    draft.Title,
                    body,
                    Destination: current.Project.Destination);
                var proposal = new ChatProposal(
                    decision,
                    IssuePublication.PayloadDigest(draft.Title, body),
                    current.Digest,
                    owner.Id,
                    objective,
                    operation,
                    draft.Title,
                    body,
                    RunId: result.RunId,
                    TargetBranch: branch);
                await AddProposalAsync(claim, proposal, null, cancellationToken).ConfigureAwait(false);
                await PublishPendingProposalAsync(context, decision, AgentActivityRole.Architect, cancellationToken)
                    .ConfigureAwait(false);
                createdCount++;
            }

            var outputLanguage = ResolveChatLanguage();
            var isChinese = outputLanguage.CultureTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
            var summary = isChinese
                ? string.Create(CultureInfo.InvariantCulture,
                    $"已基于 `{branch}` 生成 **{createdCount}** 条待确认 Issue 提案（另有 {reusedCount} 条复用已有 Issue）。请逐条点击 **Approve** 确认发布，或单独 **Reject / Revise**。")
                : string.Create(CultureInfo.InvariantCulture,
                    $"Prepared **{createdCount}** pending Issue proposal(s) from `{branch}` ({reusedCount} reused existing Issue). Review and click **Approve** individually for each Issue you want to publish.");

            await AppendAsync(
                    claim,
                    context,
                    Message(
                        "Issue Author",
                        summary,
                        result.RunId,
                        modeId: ChatModeId.AuditBranch,
                        runtime: result.Runtime,
                        modelId: result.ModelId,
                        reasoningEffort: result.ReasoningEffort,
                        tokenUsage: result.TokenUsage,
                        sessionId: result.SessionId,
                        profileDirectory: result.ProfileDirectory),
                    cancellationToken)
                .ConfigureAwait(false);
            draftPersisted = true;
            return AgentSessionRef.TryCreate(result, evidence.Project.Directory);
        }
        finally
        {
            if (!draftPersisted)
            {
                await ArchiveIfUnpersistedAsync(result, persistedSessions, evidence.Project.Directory)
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
        out IReadOnlyList<BranchAuditCandidate> selected)
    {
        selected = Array.Empty<BranchAuditCandidate>();
        if (string.IsNullOrWhiteSpace(customText))
        {
            return false;
        }

        var tokens = SplitSelectionTokens(customText);
        if (tokens.Length == 0)
        {
            return false;
        }

        var resolved = new List<BranchAuditCandidate>();
        foreach (var token in tokens)
        {
            var match = AuditSelectionToken().Match(token);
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

        if (resolved.Count == 0)
        {
            return false;
        }

        selected = resolved;
        return true;
    }

    private static string[] SplitSelectionTokens(string customText)
    {
        var lines = customText.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tokens = new List<string>();
        foreach (var rawLine in lines)
        {
            var line = rawLine;
            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                var separator = line.IndexOf(": ", StringComparison.Ordinal);
                if (separator > 2 && separator < line.Length - 2)
                {
                    var candidateBody = line[(separator + 2)..].Trim();
                    if (AuditSelectionToken().IsMatch(candidateBody))
                    {
                        line = candidateBody;
                    }
                }
            }

            foreach (var part in AuditSelectionSplitRegex().Split(line))
            {
                var trimmed = part.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    tokens.Add(trimmed);
                }
            }
        }

        return [.. tokens,];
    }

    [GeneratedRegex(@"^(A[1-9][0-9]*):\s+.+$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuditSelectionToken();

    [GeneratedRegex(@"(?:;|,\s*(?=A[1-9][0-9]*:))", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuditSelectionSplitRegex();
}