// -----------------------------------------------------------------------
// <copyright file="ChatModeRegistry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Chat;

[Singleton<IChatModeRegistry>]
internal sealed class ChatModeRegistry : IChatModeRegistry
{
    private static readonly Dictionary<ChatModeId, ChatModeDefinition> _definitions = new()
        {
            [ChatModeId.Ask] = new(
                ChatModeId.Ask,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiConversational,
                IsDefault: true,
                ShowAsQuickPreset: false,
                IconKey: "MessageTextOutline",
                SlashCommand: "/ask",
                ContextRecipeSummary: "Read-only Q&A scoped to the active view",
                PreferredRole: AgentRole.Chat),
            [ChatModeId.RecentDigest] = new(
                ChatModeId.RecentDigest,
                ChatModeInputRequirement.Immediate,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "History",
                SlashCommand: "/recent",
                ContextRecipeSummary: "Local-first digest of recent activity, tasks, and pending approvals"),
            [ChatModeId.BacklogTriage] = new(
                ChatModeId.BacklogTriage,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiConversational,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "FormatListChecks",
                SlashCommand: "/triage",
                ContextRecipeSummary: "Cross-project open Issues and Tasks prioritization",
                PreferredRole: AgentRole.Chat),
            [ChatModeId.DraftIssue] = new(
                ChatModeId.DraftIssue,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false,
                IconKey: "PlusCircleOutline",
                SlashCommand: "/issue",
                ContextRecipeSummary: "Issue deduplication list + Product/Principles guidance -> Approval card",
                PreferredRole: AgentRole.IssueAuthor),
            [ChatModeId.AnalyzeIssueDefinition] = new(
                ChatModeId.AnalyzeIssueDefinition,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "FileDocumentCheckOutline",
                SlashCommand: "/analyze",
                ContextRecipeSummary: "Issue #N definition completeness and open-questions check",
                PreferredRole: AgentRole.Prepare),
            [ChatModeId.FollowUpIssue] = new(
                ChatModeId.FollowUpIssue,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false,
                IconKey: "SourceBranchPlus",
                SlashCommand: "/followup",
                ContextRecipeSummary: "Draft a separate follow-up Issue without mutating the current item",
                PreferredRole: AgentRole.IssueAuthor),
            [ChatModeId.ExplainBlockers] = new(
                ChatModeId.ExplainBlockers,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "AlertCircleOutline",
                SlashCommand: "/blockers",
                ContextRecipeSummary: "Local Task &N stage, prerequisite, and verification blocker digest"),
            [ChatModeId.ReviseTask] = new(
                ChatModeId.ReviseTask,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false,
                IconKey: "PlaylistEdit",
                SlashCommand: "/revise",
                ContextRecipeSummary: "Task &N Definition + frozen Requirement Inventory -> Revision approval card",
                PreferredRole: AgentRole.Planning),
            [ChatModeId.ClarifyPreparation] = new(
                ChatModeId.ClarifyPreparation,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: true,
                ShowAsQuickPreset: false,
                IconKey: "CommentQuestionOutline",
                SlashCommand: "/clarify",
                ContextRecipeSummary: "Submit preparation clarification and retry planning",
                PreferredRole: AgentRole.Planning),
            [ChatModeId.SummarizeFindings] = new(
                ChatModeId.SummarizeFindings,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiConversational,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "MagnifyScan",
                SlashCommand: "/findings",
                ContextRecipeSummary: "Review candidate status and findings breakdown",
                PreferredRole: AgentRole.Chat),
            [ChatModeId.AuditSetup] = new(
                ChatModeId.AuditSetup,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "ShieldCheckOutline",
                SlashCommand: "/audit",
                ContextRecipeSummary: "Local audit of .devagents/setup.json categories, Context Map, and verify script"),
            [ChatModeId.AuditSettings] = new(
                ChatModeId.AuditSettings,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true,
                IconKey: "TuneVariant",
                SlashCommand: "/settings",
                ContextRecipeSummary: "Local audit of inherited vs. overridden settings for this scope"),
        };

    public IReadOnlyList<ChatModeDefinition> GetModes(ChatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var supportsIssueDraft = context.Project.Provider == RepositoryPlatform.GitHub;

        if (context.IssueId is not null)
        {
            return BuildList(
                supportsIssueDraft
                    ? [ChatModeId.Ask, ChatModeId.AnalyzeIssueDefinition, ChatModeId.FollowUpIssue,]
                    : [ChatModeId.Ask, ChatModeId.AnalyzeIssueDefinition,],
                ChatModeId.Ask);
        }

        if (context.TaskId is not null)
        {
            return BuildList(
                supportsIssueDraft
                    ? [ChatModeId.Ask, ChatModeId.ExplainBlockers, ChatModeId.ReviseTask, ChatModeId.FollowUpIssue,]
                    : [ChatModeId.Ask, ChatModeId.ExplainBlockers, ChatModeId.ReviseTask,],
                ChatModeId.Ask);
        }

        if (context.PreparationId is not null)
        {
            return BuildList(
                [ChatModeId.ClarifyPreparation, ChatModeId.Ask,],
                ChatModeId.ClarifyPreparation);
        }

        if (context.ReviewId is not null)
        {
            return BuildList(
                supportsIssueDraft
                    ? [ChatModeId.Ask, ChatModeId.SummarizeFindings, ChatModeId.FollowUpIssue,]
                    : [ChatModeId.Ask, ChatModeId.SummarizeFindings,],
                ChatModeId.Ask);
        }

        if (context.Tab == ChatTabKind.Reviews)
        {
            return BuildList(
                [ChatModeId.Ask, ChatModeId.RecentDigest,],
                ChatModeId.Ask);
        }

        if (context.Tab == ChatTabKind.Setup)
        {
            return BuildList(
                [ChatModeId.Ask, ChatModeId.AuditSetup,],
                ChatModeId.Ask);
        }

        if (context.Tab == ChatTabKind.Settings)
        {
            return BuildList(
                [ChatModeId.Ask, ChatModeId.AuditSettings,],
                ChatModeId.Ask);
        }

        if (context.Tab == ChatTabKind.Tasks)
        {
            return BuildList(
                [ChatModeId.Ask, ChatModeId.RecentDigest,],
                ChatModeId.Ask);
        }

        // Default / Issues tab
        return BuildList(
            supportsIssueDraft
                ? [ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage, ChatModeId.DraftIssue,]
                : [ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage,],
            ChatModeId.Ask);
    }

    public IReadOnlyList<ChatModeDefinition> GetAggregateModes(AggregateChatScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Tab switch
        {
            ChatTabKind.Tasks => BuildList([ChatModeId.Ask, ChatModeId.RecentDigest,], ChatModeId.Ask),
            ChatTabKind.Reviews => BuildList([ChatModeId.Ask, ChatModeId.RecentDigest,], ChatModeId.Ask),
            ChatTabKind.Settings => BuildList([ChatModeId.Ask, ChatModeId.AuditSettings,], ChatModeId.Ask),
            _ => BuildList([ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage,], ChatModeId.Ask),
        };
    }

    public ChatModeDefinition ResolveDefault(ChatContext context)
    {
        var modes = GetModes(context);
        return modes.FirstOrDefault(mode => mode.IsDefault) ?? modes[0];
    }

    public ChatModeDefinition ResolveDefault(AggregateChatScope scope)
    {
        var modes = GetAggregateModes(scope);
        return modes.FirstOrDefault(mode => mode.IsDefault) ?? modes[0];
    }

    public ChatModeDefinition? Find(ChatModeId id)
    {
        return _definitions.GetValueOrDefault(id);
    }

    public bool IsAllowed(ChatContext context, ChatModeId mode)
    {
        return GetModes(context).Any(item => item.Id == mode);
    }

    public bool IsAllowed(AggregateChatScope scope, ChatModeId mode)
    {
        return GetAggregateModes(scope).Any(item => item.Id == mode);
    }

    private static ChatModeDefinition[] BuildList(ChatModeId[] ids, ChatModeId defaultId)
    {
        var result = new ChatModeDefinition[ids.Length];
        for (var i = 0; i < ids.Length; i++)
        {
            var definition = _definitions[ids[i]];
            result[i] = definition with { IsDefault = ids[i] == defaultId, };
        }

        return result;
    }
}