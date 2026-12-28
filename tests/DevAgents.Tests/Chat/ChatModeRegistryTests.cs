// -----------------------------------------------------------------------
// <copyright file="ChatModeRegistryTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Tests;

internal sealed class ChatModeRegistryTests
{
    private static readonly RepositoryIdentity _githubProject = new(
        RepositoryPlatform.GitHub, new Uri("https://api.github.com"), 100);

    private static readonly RepositoryIdentity _gitlabProject = new(
        RepositoryPlatform.GitLab, new Uri("https://gitlab.com/api/v4"), 200);

    [Test]
    public async Task ResolvesProjectTabsAndItemScopesDeterministicallyAsync()
    {
        var registry = new ChatModeRegistry();
        var workspaceId = Guid.NewGuid();

        var issuesModes = registry.GetModes(new(workspaceId, _githubProject, Tab: ChatTabKind.Issues));
        await Assert.That(issuesModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo(
            [
                ChatModeId.Ask,
                ChatModeId.RecentDigest,
                ChatModeId.BacklogTriage,
                ChatModeId.DraftIssue,
                ChatModeId.AuditBranch,
            ]);
        await Assert.That(registry.ResolveDefault(new ChatContext(workspaceId, _githubProject, Tab: ChatTabKind.Issues)).Id)
            .IsEqualTo(ChatModeId.Ask);

        var tasksModes = registry.GetModes(new(workspaceId, _githubProject, Tab: ChatTabKind.Tasks));
        await Assert.That(tasksModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.RecentDigest,]);

        var issueDetailModes = registry.GetModes(new(workspaceId, _githubProject, IssueId: 12));
        await Assert.That(issueDetailModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.AnalyzeIssueDefinition, ChatModeId.FollowUpIssue,]);

        var taskDetailModes = registry.GetModes(new(workspaceId, _githubProject, TaskId: 5));
        await Assert.That(taskDetailModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.ExplainBlockers, ChatModeId.ReviseTask, ChatModeId.FollowUpIssue,]);

        var prepModes = registry.GetModes(new(workspaceId, _githubProject, PreparationId: Guid.NewGuid()));
        await Assert.That(prepModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.ClarifyPreparation, ChatModeId.Ask,]);
        await Assert.That(registry.ResolveDefault(new ChatContext(workspaceId, _githubProject, PreparationId: Guid.NewGuid())).Id)
            .IsEqualTo(ChatModeId.ClarifyPreparation);

        var reviewDetailModes = registry.GetModes(new(workspaceId, _githubProject, ReviewId: 7));
        await Assert.That(reviewDetailModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.SummarizeFindings, ChatModeId.FollowUpIssue,]);

        var reviewListModes = registry.GetModes(new(workspaceId, _githubProject, Tab: ChatTabKind.Reviews));
        await Assert.That(reviewListModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.RecentDigest,]);

        var setupModes = registry.GetModes(new(workspaceId, _githubProject, Tab: ChatTabKind.Setup));
        await Assert.That(setupModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.AuditSetup,]);

        var settingsModes = registry.GetModes(new(workspaceId, _githubProject, Tab: ChatTabKind.Settings));
        await Assert.That(settingsModes.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.AuditSettings,]);
    }

    [Test]
    public async Task GatesIssueDraftModesToGitHubAndResolvesAggregateModesAsync()
    {
        var registry = new ChatModeRegistry();
        var workspaceId = Guid.NewGuid();

        var gitlabIssues = registry.GetModes(new(workspaceId, _gitlabProject, Tab: ChatTabKind.Issues));
        await Assert.That(gitlabIssues.Any(item => item.Id is ChatModeId.DraftIssue or ChatModeId.FollowUpIssue)).IsFalse();
        await Assert.That(registry.IsAllowed(new ChatContext(workspaceId, _gitlabProject, TaskId: 1), ChatModeId.FollowUpIssue)).IsFalse();
        await Assert.That(registry.IsAllowed(new ChatContext(workspaceId, _gitlabProject, TaskId: 1), ChatModeId.ExplainBlockers)).IsTrue();

        var aggregateIssues = registry.GetAggregateModes(new());
        await Assert.That(aggregateIssues.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.RecentDigest, ChatModeId.BacklogTriage, ChatModeId.PlanProject,]);
        await Assert.That(registry.ResolveDefault(new AggregateChatScope()).Id).IsEqualTo(ChatModeId.Ask);

        var aggregateTasks = registry.GetAggregateModes(new(Tab: ChatTabKind.Tasks));
        await Assert.That(aggregateTasks.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.RecentDigest,]);

        var aggregateSettings = registry.GetAggregateModes(new(Tab: ChatTabKind.Settings));
        await Assert.That(aggregateSettings.Select(item => item.Id).ToArray())
            .IsEquivalentTo([ChatModeId.Ask, ChatModeId.AuditSettings,]);
    }
}