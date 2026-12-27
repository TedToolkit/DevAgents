// -----------------------------------------------------------------------
// <copyright file="ChatDigestCopy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

namespace DevAgents.Application.Chat;

internal sealed record ChatDigestCopy(
    string RecentDigestTitle,
    string RecentActivityHeading,
    string NoRecentActivity,
    string LocalTasksHeading,
    string NoTasksOrPreparations,
    string ObservedTasksHeading,
    string PendingApprovalsHeading,
    string NoneLabel,
    string BlockerCheckSuffix,
    string TitleLabel,
    string StatusLabel,
    string RunningSuffix,
    string BlockerLabel,
    string NoBlockerReported,
    string LatestStageLabel,
    string StageSummaryLabel,
    string PendingStateLabel,
    string ReviseTaskSuggestionReason,
    string SetupAuditTitle,
    string NoSetupAvailable,
    string BranchLabel,
    string SavedConfigLabel,
    string YesLabel,
    string NoLabel,
    string VerificationScriptLabel,
    string NotConfiguredLabel,
    string PresentLabel,
    string MissingLabel,
    string ContextCategoriesLabel,
    string MatchedFilesSuffix,
    string SettingsAuditTitle,
    string IssueSyncIntervalLabel,
    string DefaultIssueQueryLabel,
    string DefaultDeliveryModeLabel,
    string OutputLanguageLabel,
    string ConnectionLabel,
    string AgentRoleOverridesLabel,
    string OverriddenLabel,
    string InheritedLabel,
    string TaskTotalsFormat)
{
    public string FormatTaskTotals(int taskCount, int preparationCount)
    {
        return string.Format(CultureInfo.InvariantCulture, TaskTotalsFormat, taskCount, preparationCount);
    }

    private static readonly ChatDigestCopy _english = new(
        RecentDigestTitle: "### Recent Activity Digest",
        RecentActivityHeading: "**Recent Agent Activity**",
        NoRecentActivity: "- No recent activity recorded.",
        LocalTasksHeading: "**Local Tasks**",
        NoTasksOrPreparations: "- No Tasks or Preparations in this Project.",
        ObservedTasksHeading: "**Observed Tasks**",
        PendingApprovalsHeading: "**Pending Approvals**",
        NoneLabel: "None.",
        BlockerCheckSuffix: "Blocker Check",
        TitleLabel: "Title",
        StatusLabel: "Status",
        RunningSuffix: " (running)",
        BlockerLabel: "Blocker",
        NoBlockerReported: "None reported.",
        LatestStageLabel: "Latest stage",
        StageSummaryLabel: "Stage summary",
        PendingStateLabel: "Pending",
        ReviseTaskSuggestionReason: "Propose a Task Definition revision if scope or criteria need adjustment.",
        SetupAuditTitle: "### Setup Audit",
        NoSetupAvailable: "- No `.devagents/setup.json` observation is available for this branch.",
        BranchLabel: "Branch",
        SavedConfigLabel: "saved config",
        YesLabel: "yes",
        NoLabel: "no",
        VerificationScriptLabel: "Verification script",
        NotConfiguredLabel: "Not configured",
        PresentLabel: "present",
        MissingLabel: "missing",
        ContextCategoriesLabel: "Context categories",
        MatchedFilesSuffix: "matched file(s)",
        SettingsAuditTitle: "### Settings Audit",
        IssueSyncIntervalLabel: "Issue sync interval",
        DefaultIssueQueryLabel: "Default issue query",
        DefaultDeliveryModeLabel: "Default delivery mode",
        OutputLanguageLabel: "Output language",
        ConnectionLabel: "Connection",
        AgentRoleOverridesLabel: "Agent role overrides",
        OverriddenLabel: "Overridden",
        InheritedLabel: "Inherited",
        TaskTotalsFormat: "- Total: {0} Task(s), {1} Preparation(s).");

    private static readonly ChatDigestCopy _chinese = new(
        RecentDigestTitle: "### 近期动态摘要",
        RecentActivityHeading: "**近期 Agent 动态**",
        NoRecentActivity: "- 暂无近期动态记录。",
        LocalTasksHeading: "**本地任务**",
        NoTasksOrPreparations: "- 当前项目暂无任务或准备项。",
        ObservedTasksHeading: "**已观测任务**",
        PendingApprovalsHeading: "**待审批事项**",
        NoneLabel: "无。",
        BlockerCheckSuffix: "阻塞诊断",
        TitleLabel: "标题",
        StatusLabel: "状态",
        RunningSuffix: "（运行中）",
        BlockerLabel: "阻塞原因",
        NoBlockerReported: "暂无阻塞记录。",
        LatestStageLabel: "最近阶段",
        StageSummaryLabel: "阶段摘要",
        PendingStateLabel: "待处理",
        ReviseTaskSuggestionReason: "如需调整范围或验收标准，可发起任务定义修订。",
        SetupAuditTitle: "### Setup 配置审计",
        NoSetupAvailable: "- 当前分支暂无 `.devagents/setup.json` 观测信息。",
        BranchLabel: "分支",
        SavedConfigLabel: "已保存配置",
        YesLabel: "是",
        NoLabel: "否",
        VerificationScriptLabel: "校验脚本",
        NotConfiguredLabel: "未配置",
        PresentLabel: "存在",
        MissingLabel: "缺失",
        ContextCategoriesLabel: "上下文分类",
        MatchedFilesSuffix: "个匹配文件",
        SettingsAuditTitle: "### 设置审计",
        IssueSyncIntervalLabel: "Issue 同步间隔",
        DefaultIssueQueryLabel: "默认 Issue 查询",
        DefaultDeliveryModeLabel: "默认交付模式",
        OutputLanguageLabel: "输出语言",
        ConnectionLabel: "连接",
        AgentRoleOverridesLabel: "Agent 角色覆盖数",
        OverriddenLabel: "已覆盖",
        InheritedLabel: "继承",
        TaskTotalsFormat: "- 共 {0} 个任务、{1} 个准备项。");

    public static ChatDigestCopy ForCulture(string? culture)
    {
        return !string.IsNullOrWhiteSpace(culture) && culture.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? _chinese
            : _english;
    }
}