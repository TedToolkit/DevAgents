using Avalonia.Controls;

namespace TedToolkit.DevAgents.Desktop;

internal static class DesktopLocalizationResources
{
    private const string MarkerKey = "__DevAgentsLocalizationDictionary";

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
            if (merged[i] is ResourceDictionary existing && existing.ContainsKey(MarkerKey))
            {
                merged[i] = dictionary;
                return;
            }
        }

        merged.Add(dictionary);
    }

    public static ResourceDictionary Build()
    {
        var dictionary = new ResourceDictionary();
        dictionary[MarkerKey] = true;

        dictionary["Loc.Common.AppName"] = Localization.Common.AppName;
        dictionary["Loc.Common.Available"] = Localization.Common.Available;
        dictionary["Loc.Common.Missing"] = Localization.Common.Missing;
        dictionary["Loc.Common.Present"] = Localization.Common.Present;
        dictionary["Loc.Common.Unknown"] = Localization.Common.Unknown;
        dictionary["Loc.Common.Unavailable"] = Localization.Common.Unavailable;
        dictionary["Loc.Common.Close"] = Localization.Common.Close;
        dictionary["Loc.Common.Connect"] = Localization.Common.Connect;
        dictionary["Loc.Common.Reconnect"] = Localization.Common.Reconnect;
        dictionary["Loc.Common.Refresh"] = Localization.Common.Refresh;
        dictionary["Loc.Common.Connected"] = Localization.Common.Connected;

        dictionary["Loc.Menu.ToggleProjectNavigation"] = Localization.Menu.ToggleProjectNavigation;
        dictionary["Loc.Menu.MainMenu"] = Localization.Menu.MainMenu;
        dictionary["Loc.Menu.MainMenuName"] = Localization.Menu.MainMenuName;
        dictionary["Loc.Menu.WorkspaceMenuName"] = Localization.Menu.WorkspaceMenuName;
        dictionary["Loc.Menu.File"] = Localization.Menu.File;
        dictionary["Loc.Menu.View"] = Localization.Menu.View;
        dictionary["Loc.Menu.WorkspaceHome"] = Localization.Menu.WorkspaceHome;
        dictionary["Loc.Menu.OpenFolder"] = Localization.Menu.OpenFolder;
        dictionary["Loc.Menu.ApplicationSettings"] = Localization.Menu.ApplicationSettings;
        dictionary["Loc.Menu.Exit"] = Localization.Menu.Exit;
        dictionary["Loc.Menu.Tasks"] = Localization.Menu.Tasks;
        dictionary["Loc.Menu.Reviews"] = Localization.Menu.Reviews;
        dictionary["Loc.Menu.Repository"] = Localization.Menu.Repository;
        dictionary["Loc.Menu.RecentWorkspaces"] = Localization.Menu.RecentWorkspaces;
        dictionary["Loc.Menu.CloseWorkspace"] = Localization.Menu.CloseWorkspace;

        dictionary["Loc.Nav.Tasks"] = Localization.Nav.Tasks;
        dictionary["Loc.Nav.Reviews"] = Localization.Nav.Reviews;
        dictionary["Loc.Nav.Projects"] = Localization.Nav.Projects;
        dictionary["Loc.Nav.DiscoverRepositories"] = Localization.Nav.DiscoverRepositories;

        dictionary["Loc.Reviews.Title"] = Localization.Reviews.Title;
        dictionary["Loc.Reviews.AllReviews"] = Localization.Reviews.AllReviews;
        dictionary["Loc.Reviews.PrMr"] = Localization.Reviews.PrMr;
        dictionary["Loc.Reviews.ColumnTitle"] = Localization.Reviews.ColumnTitle;
        dictionary["Loc.Reviews.Status"] = Localization.Reviews.Status;
        dictionary["Loc.Reviews.Author"] = Localization.Reviews.Author;
        dictionary["Loc.Reviews.NoReviews"] = Localization.Reviews.NoReviews;
        dictionary["Loc.Reviews.Unavailable"] = Localization.Reviews.Unavailable;

        dictionary["Loc.Repository.Title"] = Localization.Repository.Title;
        dictionary["Loc.Repository.InspectTitle"] = Localization.Repository.InspectTitle;
        dictionary["Loc.Repository.Provider"] = Localization.Repository.Provider;
        dictionary["Loc.Repository.ApiBaseUrl"] = Localization.Repository.ApiBaseUrl;
        dictionary["Loc.Repository.RepositoryPath"] = Localization.Repository.RepositoryPath;
        dictionary["Loc.Repository.CredentialVariable"] = Localization.Repository.CredentialVariable;
        dictionary["Loc.Repository.LocalCheckout"] = Localization.Repository.LocalCheckout;
        dictionary["Loc.Repository.InspectButton"] = Localization.Repository.InspectButton;

        dictionary["Loc.Chat.Title"] = Localization.Chat.Title;
        dictionary["Loc.Chat.NoResponse"] = Localization.Chat.NoResponse;
        dictionary["Loc.Chat.ConnectToEnable"] = Localization.Chat.ConnectToEnable;
        dictionary["Loc.Chat.PromptPlaceholder"] = Localization.Chat.PromptPlaceholder;
        dictionary["Loc.Chat.PrepareAndPublishIssue"] = Localization.Chat.PrepareAndPublishIssue;
        dictionary["Loc.Chat.Issue"] = Localization.Chat.Issue;
        dictionary["Loc.Chat.CancelAnalysis"] = Localization.Chat.CancelAnalysis;
        dictionary["Loc.Chat.CancelIssuePreparation"] = Localization.Chat.CancelIssuePreparation;
        dictionary["Loc.Chat.VoiceUnavailable"] = Localization.Chat.VoiceUnavailable;
        dictionary["Loc.Chat.RunAnalysis"] = Localization.Chat.RunAnalysis;
        dictionary["Loc.Chat.SendMessage"] = Localization.Chat.SendMessage;

        dictionary["Loc.StatusBar.BacklogTasks"] = Localization.StatusBar.BacklogTasks;
        dictionary["Loc.StatusBar.ReadyTasks"] = Localization.StatusBar.ReadyTasks;
        dictionary["Loc.StatusBar.RunningTasks"] = Localization.StatusBar.RunningTasks;
        dictionary["Loc.StatusBar.BlockedTasks"] = Localization.StatusBar.BlockedTasks;
        dictionary["Loc.StatusBar.TasksInReview"] = Localization.StatusBar.TasksInReview;
        dictionary["Loc.StatusBar.TasksAwaitingMerge"] = Localization.StatusBar.TasksAwaitingMerge;
        dictionary["Loc.StatusBar.PausedTasks"] = Localization.StatusBar.PausedTasks;
        dictionary["Loc.StatusBar.CompletedTasks"] = Localization.StatusBar.CompletedTasks;
        dictionary["Loc.StatusBar.FailedTasks"] = Localization.StatusBar.FailedTasks;
        dictionary["Loc.StatusBar.CanceledTasks"] = Localization.StatusBar.CanceledTasks;
        dictionary["Loc.StatusBar.SubscriptionUsage"] = Localization.StatusBar.SubscriptionUsage;
        dictionary["Loc.StatusBar.LocalRuntime"] = Localization.StatusBar.LocalRuntime;

        dictionary["Loc.Settings.Title"] = Localization.Settings.Title;
        dictionary["Loc.Settings.CloseTooltip"] = Localization.Settings.CloseTooltip;
        dictionary["Loc.Settings.CloseName"] = Localization.Settings.CloseName;

        dictionary["Loc.Agents.Tab"] = Localization.Agents.Tab;
        dictionary["Loc.Agents.Title"] = Localization.Agents.Title;
        dictionary["Loc.Agents.Subtitle"] = Localization.Agents.Subtitle;
        dictionary["Loc.Agents.Runtimes"] = Localization.Agents.Runtimes;
        dictionary["Loc.Agents.Codex"] = Localization.Agents.Codex;
        dictionary["Loc.Agents.ClaudeCode"] = Localization.Agents.ClaudeCode;
        dictionary["Loc.Agents.Antigravity"] = Localization.Agents.Antigravity;
        dictionary["Loc.Agents.SignIn"] = Localization.Agents.SignIn;
        dictionary["Loc.Agents.CancelSignIn"] = Localization.Agents.CancelSignIn;
        dictionary["Loc.Agents.RefreshTooltip"] = Localization.Agents.RefreshTooltip;
        dictionary["Loc.Agents.RefreshName"] = Localization.Agents.RefreshName;
        dictionary["Loc.Agents.OpenBrowser"] = Localization.Agents.OpenBrowser;
        dictionary["Loc.Agents.CheckingRuntime"] = Localization.Agents.CheckingRuntime;
        dictionary["Loc.Agents.DefaultExecution"] = Localization.Agents.DefaultExecution;
        dictionary["Loc.Agents.DefaultRuntime"] = Localization.Agents.DefaultRuntime;
        dictionary["Loc.Agents.DefaultRuntimeHint"] = Localization.Agents.DefaultRuntimeHint;
        dictionary["Loc.Agents.Model"] = Localization.Agents.Model;
        dictionary["Loc.Agents.ReasoningEffort"] = Localization.Agents.ReasoningEffort;
        dictionary["Loc.Agents.SubscriptionUsage"] = Localization.Agents.SubscriptionUsage;
        dictionary["Loc.Agents.NoUsageWindows"] = Localization.Agents.NoUsageWindows;
        dictionary["Loc.Agents.Orchestration"] = Localization.Agents.Orchestration;
        dictionary["Loc.Agents.AgentAllocation"] = Localization.Agents.AgentAllocation;
        dictionary["Loc.Agents.MaxConcurrentAgents"] = Localization.Agents.MaxConcurrentAgents;
        dictionary["Loc.Agents.RoleSpecificRuntimes"] = Localization.Agents.RoleSpecificRuntimes;

        dictionary["Loc.EngineeringTools.Tab"] = Localization.EngineeringTools.Tab;
        dictionary["Loc.EngineeringTools.Title"] = Localization.EngineeringTools.Title;
        dictionary["Loc.EngineeringTools.Subtitle"] = Localization.EngineeringTools.Subtitle;
        dictionary["Loc.EngineeringTools.Passenger"] = Localization.EngineeringTools.Passenger;
        dictionary["Loc.EngineeringTools.PassengerDescription"] = Localization.EngineeringTools.PassengerDescription;
        dictionary["Loc.EngineeringTools.RefreshTooltip"] = Localization.EngineeringTools.RefreshTooltip;
        dictionary["Loc.EngineeringTools.RefreshName"] = Localization.EngineeringTools.RefreshName;
        dictionary["Loc.EngineeringTools.Installation"] = Localization.EngineeringTools.Installation;

        dictionary["Loc.Appearance.Tab"] = Localization.Appearance.Tab;
        dictionary["Loc.Appearance.Title"] = Localization.Appearance.Title;
        dictionary["Loc.Appearance.Language"] = Localization.Appearance.Language;
        dictionary["Loc.Appearance.LanguageDescription"] = Localization.Appearance.LanguageDescription;
        dictionary["Loc.Appearance.Theme"] = Localization.Appearance.Theme;
        dictionary["Loc.Appearance.ThemeDescription"] = Localization.Appearance.ThemeDescription;

        dictionary["Loc.Welcome.RecentWorkspaces"] = Localization.Welcome.RecentWorkspaces;
        dictionary["Loc.Welcome.RecentSubtitle"] = Localization.Welcome.RecentSubtitle;
        dictionary["Loc.Welcome.SearchPlaceholder"] = Localization.Welcome.SearchPlaceholder;
        dictionary["Loc.Welcome.NoMatchingWorkspaces"] = Localization.Welcome.NoMatchingWorkspaces;
        dictionary["Loc.Welcome.FolderUnavailable"] = Localization.Welcome.FolderUnavailable;
        dictionary["Loc.Welcome.ShowInFolder"] = Localization.Welcome.ShowInFolder;
        dictionary["Loc.Welcome.RemoveFromList"] = Localization.Welcome.RemoveFromList;

        dictionary["Loc.Connection.Title"] = Localization.Connection.Title;
        dictionary["Loc.Connection.Subtitle"] = Localization.Connection.Subtitle;
        dictionary["Loc.Connection.AccountsPlaceholder"] = Localization.Connection.AccountsPlaceholder;
        dictionary["Loc.Connection.ReconnectRequired"] = Localization.Connection.ReconnectRequired;
        dictionary["Loc.Connection.SessionOnly"] = Localization.Connection.SessionOnly;
        dictionary["Loc.Connection.TokenPlaceholder"] = Localization.Connection.TokenPlaceholder;
        dictionary["Loc.Connection.AllowSessionOnly"] = Localization.Connection.AllowSessionOnly;
        dictionary["Loc.Connection.ConnectGitHub"] = Localization.Connection.ConnectGitHub;
        dictionary["Loc.Connection.AllowSessionOnlyShort"] = Localization.Connection.AllowSessionOnlyShort;

        dictionary["Loc.Workspace.RepositoryAccessTooltip"] = Localization.Workspace.RepositoryAccessTooltip;
        dictionary["Loc.Workspace.NoRepositoriesFound"] = Localization.Workspace.NoRepositoriesFound;
        dictionary["Loc.Workspace.ConnectRepositoryTitle"] = Localization.Workspace.ConnectRepositoryTitle;
        dictionary["Loc.Workspace.RemoteSetupHint"] = Localization.Workspace.RemoteSetupHint;
        dictionary["Loc.Workspace.RemoteAddressPlaceholder"] = Localization.Workspace.RemoteAddressPlaceholder;
        dictionary["Loc.Workspace.ChooseGitHubRemote"] = Localization.Workspace.ChooseGitHubRemote;
        dictionary["Loc.Workspace.SelectGitHubConnection"] = Localization.Workspace.SelectGitHubConnection;
        dictionary["Loc.Workspace.NewToken"] = Localization.Workspace.NewToken;
        dictionary["Loc.Workspace.TokenScopeHint"] = Localization.Workspace.TokenScopeHint;
        dictionary["Loc.Workspace.RelinkCheckout"] = Localization.Workspace.RelinkCheckout;
        dictionary["Loc.Workspace.RefreshGitRemotes"] = Localization.Workspace.RefreshGitRemotes;

        dictionary["Loc.Issues.Tab"] = Localization.Issues.Tab;
        dictionary["Loc.Issues.SearchPlaceholder"] = Localization.Issues.SearchPlaceholder;
        dictionary["Loc.Issues.Candidates"] = Localization.Issues.Candidates;
        dictionary["Loc.Issues.CandidatesTooltip"] = Localization.Issues.CandidatesTooltip;
        dictionary["Loc.Issues.RefreshTooltip"] = Localization.Issues.RefreshTooltip;
        dictionary["Loc.Issues.ReconnectGitHub"] = Localization.Issues.ReconnectGitHub;
        dictionary["Loc.Issues.NewestFirstTooltip"] = Localization.Issues.NewestFirstTooltip;
        dictionary["Loc.Issues.MatchesIntakeTooltip"] = Localization.Issues.MatchesIntakeTooltip;
        dictionary["Loc.Issues.OpenOnGitHub"] = Localization.Issues.OpenOnGitHub;
        dictionary["Loc.Issues.TasksUnavailable"] = Localization.Issues.TasksUnavailable;

        dictionary["Loc.ProjectSettings.Tab"] = Localization.ProjectSettings.Tab;
        dictionary["Loc.ProjectSettings.Connection"] = Localization.ProjectSettings.Connection;
        dictionary["Loc.ProjectSettings.TargetBranchOverride"] = Localization.ProjectSettings.TargetBranchOverride;
        dictionary["Loc.ProjectSettings.DefaultBranchPlaceholder"] = Localization.ProjectSettings.DefaultBranchPlaceholder;
        dictionary["Loc.ProjectSettings.IssueRefreshInterval"] = Localization.ProjectSettings.IssueRefreshInterval;
        dictionary["Loc.ProjectSettings.IssueIntake"] = Localization.ProjectSettings.IssueIntake;
        dictionary["Loc.ProjectSettings.IssueIntakeHint"] = Localization.ProjectSettings.IssueIntakeHint;
        dictionary["Loc.ProjectSettings.Assignee"] = Localization.ProjectSettings.Assignee;
        dictionary["Loc.ProjectSettings.SpecificAccountPlaceholder"] = Localization.ProjectSettings.SpecificAccountPlaceholder;
        dictionary["Loc.ProjectSettings.RequiredLabels"] = Localization.ProjectSettings.RequiredLabels;
        dictionary["Loc.ProjectSettings.Milestone"] = Localization.ProjectSettings.Milestone;

        dictionary["Loc.Setup.Tab"] = Localization.Setup.Tab;
        dictionary["Loc.Setup.EngineeringGuidance"] = Localization.Setup.EngineeringGuidance;
        dictionary["Loc.Setup.CheckTargetRevision"] = Localization.Setup.CheckTargetRevision;

        return dictionary;
    }
}