// -----------------------------------------------------------------------
// <copyright file="DesktopLocalizationResources.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

namespace TedToolkit.DevAgents.Desktop.Services;

internal static class DesktopLocalizationResources
{
    private const string MARKER_KEY = "__DevAgentsLocalizationDictionary";

    public static void Apply(Avalonia.Application? application)
    {
        if (application is null)
        {
            return;
        }

        var dictionary = Build();
        var merged = application.Resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i] is ResourceDictionary existing && existing.ContainsKey(MARKER_KEY))
            {
                merged[i] = dictionary;
                return;
            }
        }

        merged.Add(dictionary);
    }

    public static ResourceDictionary Build()
    {
        return new()
        {
            [MARKER_KEY] = true,
            ["Loc.Tasks.PrepareAndQueue"] = Localization.Tasks.PrepareAndQueue,
            ["Loc.Tasks.PrepareOnly"] = Localization.Tasks.PrepareOnly,
            ["Loc.Tasks.Queue"] = Localization.Tasks.Queue,
            ["Loc.Tasks.Requests"] = Localization.Tasks.Requests,
            ["Loc.Tasks.NeedsInput"] = Localization.Tasks.NeedsInput,
            ["Loc.Tasks.Retry"] = Localization.Tasks.Retry,
            ["Loc.Common.AppName"] = Localization.Common.AppName,
            ["Loc.Common.Missing"] = Localization.Common.Missing,
            ["Loc.Common.Present"] = Localization.Common.Present,
            ["Loc.Common.Unavailable"] = Localization.Common.Unavailable,
            ["Loc.Common.Close"] = Localization.Common.Close,
            ["Loc.Common.Connect"] = Localization.Common.Connect,
            ["Loc.Common.Reconnect"] = Localization.Common.Reconnect,
            ["Loc.Common.Connected"] = Localization.Common.Connected,
            ["Loc.Menu.ToggleProjectNavigation"] = Localization.Menu.ToggleProjectNavigation,
            ["Loc.Menu.MainMenu"] = Localization.Menu.MainMenu,
            ["Loc.Menu.MainMenuName"] = Localization.Menu.MainMenuName,
            ["Loc.Menu.WorkspaceMenuName"] = Localization.Menu.WorkspaceMenuName,
            ["Loc.Menu.File"] = Localization.Menu.File,
            ["Loc.Menu.View"] = Localization.Menu.View,
            ["Loc.Menu.WorkspaceHome"] = Localization.Menu.WorkspaceHome,
            ["Loc.Menu.OpenFolder"] = Localization.Menu.OpenFolder,
            ["Loc.Menu.ApplicationSettings"] = Localization.Menu.ApplicationSettings,
            ["Loc.Menu.Exit"] = Localization.Menu.Exit,
            ["Loc.Menu.Tasks"] = Localization.Menu.Tasks,
            ["Loc.Menu.Reviews"] = Localization.Menu.Reviews,
            ["Loc.Menu.Repository"] = Localization.Menu.Repository,
            ["Loc.Menu.RecentWorkspaces"] = Localization.Menu.RecentWorkspaces,
            ["Loc.Menu.CloseWorkspace"] = Localization.Menu.CloseWorkspace,
            ["Loc.Nav.Tasks"] = Localization.Nav.Tasks,
            ["Loc.Nav.Reviews"] = Localization.Nav.Reviews,
            ["Loc.Nav.Projects"] = Localization.Nav.Projects,
            ["Loc.Nav.SearchProjectsPlaceholder"] = Localization.Nav.SearchProjectsPlaceholder,
            ["Loc.Nav.DiscoverRepositories"] = Localization.Nav.DiscoverRepositories,
            ["Loc.Reviews.Title"] = Localization.Reviews.Title,
            ["Loc.Reviews.AllReviews"] = Localization.Reviews.AllReviews,
            ["Loc.Reviews.PrMr"] = Localization.Reviews.PrMr,
            ["Loc.Reviews.ColumnTitle"] = Localization.Reviews.ColumnTitle,
            ["Loc.Reviews.Status"] = Localization.Reviews.Status,
            ["Loc.Reviews.Author"] = Localization.Reviews.Author,
            ["Loc.Reviews.NoReviews"] = Localization.Reviews.NoReviews,
            ["Loc.Reviews.Unavailable"] = Localization.Reviews.Unavailable,
            ["Loc.Repository.Title"] = Localization.Repository.Title,
            ["Loc.Repository.InspectTitle"] = Localization.Repository.InspectTitle,
            ["Loc.Repository.Provider"] = Localization.Repository.Provider,
            ["Loc.Repository.ApiBaseUrl"] = Localization.Repository.ApiBaseUrl,
            ["Loc.Repository.RepositoryPath"] = Localization.Repository.RepositoryPath,
            ["Loc.Repository.CredentialVariable"] = Localization.Repository.CredentialVariable,
            ["Loc.Repository.LocalCheckout"] = Localization.Repository.LocalCheckout,
            ["Loc.Repository.InspectButton"] = Localization.Repository.InspectButton,
            ["Loc.Chat.Title"] = Localization.Chat.Title,
            ["Loc.Chat.ProjectScope"] = Localization.Chat.ProjectScope,
            ["Loc.Chat.TaskScope"] = Localization.Chat.TaskScope,
            ["Loc.Chat.PreparationScope"] = Localization.Chat.PreparationScope,
            ["Loc.Chat.Refresh"] = Localization.Chat.Refresh,
            ["Loc.Chat.PendingDecisions"] = Localization.Chat.PendingDecisions,
            ["Loc.Chat.PrepareIssue"] = Localization.Chat.PrepareIssue,
            ["Loc.Chat.ReviseTask"] = Localization.Chat.ReviseTask,
            ["Loc.Chat.Clarify"] = Localization.Chat.Clarify,
            ["Loc.Chat.Approve"] = Localization.Chat.Approve,
            ["Loc.Chat.Reject"] = Localization.Chat.Reject,
            ["Loc.Chat.Revise"] = Localization.Chat.Revise,
            ["Loc.Chat.Cancel"] = Localization.Chat.Cancel,
            ["Loc.Chat.Revising"] = Localization.Chat.Revising,
            ["Loc.Chat.InteractiveRequest"] = Localization.Chat.InteractiveRequest,
            ["Loc.Chat.NoResponse"] = Localization.Chat.NoResponse,
            ["Loc.Chat.ConnectToEnable"] = Localization.Chat.ConnectToEnable,
            ["Loc.Chat.PromptPlaceholder"] = Localization.Chat.PromptPlaceholder,
            ["Loc.Chat.Issue"] = Localization.Chat.Issue,
            ["Loc.Chat.CancelAnalysis"] = Localization.Chat.CancelAnalysis,
            ["Loc.Chat.SendMessage"] = Localization.Chat.SendMessage,
            ["Loc.StatusBar.BacklogTasks"] = Localization.StatusBar.BacklogTasks,
            ["Loc.StatusBar.ReadyTasks"] = Localization.StatusBar.ReadyTasks,
            ["Loc.StatusBar.RunningTasks"] = Localization.StatusBar.RunningTasks,
            ["Loc.StatusBar.BlockedTasks"] = Localization.StatusBar.BlockedTasks,
            ["Loc.StatusBar.TasksInReview"] = Localization.StatusBar.TasksInReview,
            ["Loc.StatusBar.TasksAwaitingMerge"] = Localization.StatusBar.TasksAwaitingMerge,
            ["Loc.StatusBar.PausedTasks"] = Localization.StatusBar.PausedTasks,
            ["Loc.StatusBar.CompletedTasks"] = Localization.StatusBar.CompletedTasks,
            ["Loc.StatusBar.FailedTasks"] = Localization.StatusBar.FailedTasks,
            ["Loc.StatusBar.CanceledTasks"] = Localization.StatusBar.CanceledTasks,
            ["Loc.StatusBar.SubscriptionUsage"] = Localization.StatusBar.SubscriptionUsage,
            ["Loc.StatusBar.LocalRuntime"] = Localization.StatusBar.LocalRuntime,
            ["Loc.Settings.Title"] = Localization.Settings.Title,
            ["Loc.Settings.CloseTooltip"] = Localization.Settings.CloseTooltip,
            ["Loc.Settings.CloseName"] = Localization.Settings.CloseName,
            ["Loc.Agents.Tab"] = Localization.Agents.Tab,
            ["Loc.Agents.Title"] = Localization.Agents.Title,
            ["Loc.Agents.Subtitle"] = Localization.Agents.Subtitle,
            ["Loc.Agents.Runtimes"] = Localization.Agents.Runtimes,
            ["Loc.Agents.Codex"] = Localization.Agents.Codex,
            ["Loc.Agents.ClaudeCode"] = Localization.Agents.ClaudeCode,
            ["Loc.Agents.Antigravity"] = Localization.Agents.Antigravity,
            ["Loc.Agents.SignIn"] = Localization.Agents.SignIn,
            ["Loc.Agents.CancelSignIn"] = Localization.Agents.CancelSignIn,
            ["Loc.Agents.RefreshTooltip"] = Localization.Agents.RefreshTooltip,
            ["Loc.Agents.RefreshName"] = Localization.Agents.RefreshName,
            ["Loc.Agents.OpenBrowser"] = Localization.Agents.OpenBrowser,
            ["Loc.Agents.CheckingRuntime"] = Localization.Agents.CheckingRuntime,
            ["Loc.Agents.DefaultExecution"] = Localization.Agents.DefaultExecution,
            ["Loc.Agents.DefaultRuntime"] = Localization.Agents.DefaultRuntime,
            ["Loc.Agents.DefaultRuntimeHint"] = Localization.Agents.DefaultRuntimeHint,
            ["Loc.Agents.Model"] = Localization.Agents.Model,
            ["Loc.Agents.ReasoningEffort"] = Localization.Agents.ReasoningEffort,
            ["Loc.Agents.SubscriptionUsage"] = Localization.Agents.SubscriptionUsage,
            ["Loc.Agents.NoUsageWindows"] = Localization.Agents.NoUsageWindows,
            ["Loc.Agents.Orchestration"] = Localization.Agents.Orchestration,
            ["Loc.Agents.AgentAllocation"] = Localization.Agents.AgentAllocation,
            ["Loc.Agents.MaxConcurrentAgents"] = Localization.Agents.MaxConcurrentAgents,
            ["Loc.Agents.RoleSpecificRuntimes"] = Localization.Agents.RoleSpecificRuntimes,
            ["Loc.EngineeringTools.Tab"] = Localization.EngineeringTools.Tab,
            ["Loc.EngineeringTools.Title"] = Localization.EngineeringTools.Title,
            ["Loc.EngineeringTools.Subtitle"] = Localization.EngineeringTools.Subtitle,
            ["Loc.EngineeringTools.Passenger"] = Localization.EngineeringTools.Passenger,
            ["Loc.EngineeringTools.PassengerDescription"] = Localization.EngineeringTools.PassengerDescription,
            ["Loc.EngineeringTools.RefreshTooltip"] = Localization.EngineeringTools.RefreshTooltip,
            ["Loc.EngineeringTools.RefreshName"] = Localization.EngineeringTools.RefreshName,
            ["Loc.EngineeringTools.Installation"] = Localization.EngineeringTools.Installation,
            ["Loc.Appearance.Tab"] = Localization.Appearance.Tab,
            ["Loc.Appearance.Title"] = Localization.Appearance.Title,
            ["Loc.Appearance.Language"] = Localization.Appearance.Language,
            ["Loc.Appearance.LanguageDescription"] = Localization.Appearance.LanguageDescription,
            ["Loc.Appearance.Theme"] = Localization.Appearance.Theme,
            ["Loc.Appearance.ThemeDescription"] = Localization.Appearance.ThemeDescription,
            ["Loc.Welcome.RecentWorkspaces"] = Localization.Welcome.RecentWorkspaces,
            ["Loc.Welcome.RecentSubtitle"] = Localization.Welcome.RecentSubtitle,
            ["Loc.Welcome.SearchPlaceholder"] = Localization.Welcome.SearchPlaceholder,
            ["Loc.Welcome.NoMatchingWorkspaces"] = Localization.Welcome.NoMatchingWorkspaces,
            ["Loc.Welcome.FolderUnavailable"] = Localization.Welcome.FolderUnavailable,
            ["Loc.Welcome.ShowInFolder"] = Localization.Welcome.ShowInFolder,
            ["Loc.Welcome.RemoveFromList"] = Localization.Welcome.RemoveFromList,
            ["Loc.Connection.Title"] = Localization.Connection.Title,
            ["Loc.Connection.Subtitle"] = Localization.Connection.Subtitle,
            ["Loc.Connection.AccountsPlaceholder"] = Localization.Connection.AccountsPlaceholder,
            ["Loc.Connection.ReconnectRequired"] = Localization.Connection.ReconnectRequired,
            ["Loc.Connection.SessionOnly"] = Localization.Connection.SessionOnly,
            ["Loc.Connection.TokenPlaceholder"] = Localization.Connection.TokenPlaceholder,
            ["Loc.Connection.AllowSessionOnly"] = Localization.Connection.AllowSessionOnly,
            ["Loc.Connection.ConnectGitHub"] = Localization.Connection.ConnectGitHub,
            ["Loc.Connection.AllowSessionOnlyShort"] = Localization.Connection.AllowSessionOnlyShort,
            ["Loc.Workspace.RepositoryAccessTooltip"] = Localization.Workspace.RepositoryAccessTooltip,
            ["Loc.Workspace.NoRepositoriesFound"] = Localization.Workspace.NoRepositoriesFound,
            ["Loc.Workspace.ConnectRepositoryTitle"] = Localization.Workspace.ConnectRepositoryTitle,
            ["Loc.Workspace.RemoteSetupHint"] = Localization.Workspace.RemoteSetupHint,
            ["Loc.Workspace.RemoteAddressPlaceholder"] = Localization.Workspace.RemoteAddressPlaceholder,
            ["Loc.Workspace.ChooseGitHubRemote"] = Localization.Workspace.ChooseGitHubRemote,
            ["Loc.Workspace.SelectGitHubConnection"] = Localization.Workspace.SelectGitHubConnection,
            ["Loc.Workspace.NewToken"] = Localization.Workspace.NewToken,
            ["Loc.Workspace.TokenScopeHint"] = Localization.Workspace.TokenScopeHint,
            ["Loc.Workspace.RelinkCheckout"] = Localization.Workspace.RelinkCheckout,
            ["Loc.Workspace.RefreshGitRemotes"] = Localization.Workspace.RefreshGitRemotes,
            ["Loc.Issues.Tab"] = Localization.Issues.Tab,
            ["Loc.Issues.SearchPlaceholder"] = Localization.Issues.SearchPlaceholder,
            ["Loc.Issues.Candidates"] = Localization.Issues.Candidates,
            ["Loc.Issues.CandidatesTooltip"] = Localization.Issues.CandidatesTooltip,
            ["Loc.Issues.RefreshTooltip"] = Localization.Issues.RefreshTooltip,
            ["Loc.Issues.ReconnectGitHub"] = Localization.Issues.ReconnectGitHub,
            ["Loc.Issues.NewestFirstTooltip"] = Localization.Issues.NewestFirstTooltip,
            ["Loc.Issues.MatchesIntakeTooltip"] = Localization.Issues.MatchesIntakeTooltip,
            ["Loc.Issues.OpenOnGitHub"] = Localization.Issues.OpenOnGitHub,
            ["Loc.Issues.TasksUnavailable"] = Localization.Issues.TasksUnavailable,
            ["Loc.ProjectSettings.Tab"] = Localization.ProjectSettings.Tab,
            ["Loc.ProjectSettings.Connection"] = Localization.ProjectSettings.Connection,
            ["Loc.ProjectSettings.TargetBranchOverride"] = Localization.ProjectSettings.TargetBranchOverride,
            ["Loc.ProjectSettings.DefaultBranchPlaceholder"] = Localization.ProjectSettings.DefaultBranchPlaceholder,
            ["Loc.ProjectSettings.IssueRefreshInterval"] = Localization.ProjectSettings.IssueRefreshInterval,
            ["Loc.ProjectSettings.IssueIntake"] = Localization.ProjectSettings.IssueIntake,
            ["Loc.ProjectSettings.IssueIntakeHint"] = Localization.ProjectSettings.IssueIntakeHint,
            ["Loc.ProjectSettings.Assignee"] = Localization.ProjectSettings.Assignee,
            ["Loc.ProjectSettings.SpecificAccountPlaceholder"] = Localization.ProjectSettings.SpecificAccountPlaceholder,
            ["Loc.ProjectSettings.RequiredLabels"] = Localization.ProjectSettings.RequiredLabels,
            ["Loc.ProjectSettings.Milestone"] = Localization.ProjectSettings.Milestone,
            ["Loc.Setup.Tab"] = Localization.Setup.Tab,
            ["Loc.Setup.EngineeringGuidance"] = Localization.Setup.EngineeringGuidance,
            ["Loc.Setup.CheckTargetRevision"] = Localization.Setup.CheckTargetRevision,
        };
    }
}