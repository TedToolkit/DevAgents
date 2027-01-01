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
                ShowAsQuickPreset: false),
        [ChatModeId.RecentDigest] = new(
                ChatModeId.RecentDigest,
                ChatModeInputRequirement.Immediate,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.BacklogTriage] = new(
                ChatModeId.BacklogTriage,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiConversational,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.PlanProject] = new(
                ChatModeId.PlanProject,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiConversational,
                IsDefault: false,
                ShowAsQuickPreset: false),
        [ChatModeId.DraftIssue] = new(
                ChatModeId.DraftIssue,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false),
        [ChatModeId.AnalyzeIssueDefinition] = new(
                ChatModeId.AnalyzeIssueDefinition,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.FollowUpIssue] = new(
                ChatModeId.FollowUpIssue,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false),
        [ChatModeId.ExplainBlockers] = new(
                ChatModeId.ExplainBlockers,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.ReviseTask] = new(
                ChatModeId.ReviseTask,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false),
        [ChatModeId.ClarifyPreparation] = new(
                ChatModeId.ClarifyPreparation,
                ChatModeInputRequirement.Required,
                ChatModeExecutionKind.AiProposal,
                IsDefault: true,
                ShowAsQuickPreset: false),
        [ChatModeId.SummarizeFindings] = new(
                ChatModeId.SummarizeFindings,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiConversational,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.AuditSetup] = new(
                ChatModeId.AuditSetup,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.AuditSettings] = new(
                ChatModeId.AuditSettings,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.Deterministic,
                IsDefault: false,
                ShowAsQuickPreset: true),
        [ChatModeId.AuditBranch] = new(
                ChatModeId.AuditBranch,
                ChatModeInputRequirement.Optional,
                ChatModeExecutionKind.AiProposal,
                IsDefault: false,
                ShowAsQuickPreset: false),
    };

    public IReadOnlyList<ChatModeDefinition> GetModes(ChatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var supportsIssueDraft = context.Project.Provider is RepositoryPlatform.GitHub or RepositoryPlatform.GitLab;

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
                ? [ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage, ChatModeId.DraftIssue, ChatModeId.AuditBranch,]
                : [ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage, ChatModeId.AuditBranch,],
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
            _ => BuildList([ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage, ChatModeId.PlanProject,], ChatModeId.Ask),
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