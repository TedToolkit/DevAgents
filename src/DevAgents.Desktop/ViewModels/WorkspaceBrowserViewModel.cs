// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel : ObservableObject
{
    private readonly IWorkspaceService _workspace;

    private readonly ITaskService? _taskService;

    private readonly IManagedIssueService? _managedIssueService;

    private readonly IProjectObjectResolver? _projectObjectResolver;

    private readonly HashSet<Guid> _defaultConnectionAttempts = [];

    private readonly Dictionary<Guid, DateTimeOffset> _projectRefreshTimes = [];

    private bool _applying;

    private bool _running;

    private bool _switching;

    private bool _synchronizingNavigation;

    private CancellationToken _windowCancellation;

    private long _workspaceGeneration;

    private Task _settingsSave = Task.CompletedTask;

    public WorkspaceBrowserViewModel(IWorkspaceService workspace, ITaskService? tasks = null,
        IManagedIssueService? managedIssues = null, IProjectObjectResolver? resolver = null)
    {
        _workspace = workspace;
        _taskService = tasks;
        _managedIssueService = managedIssues;
        _projectObjectResolver = resolver;
        RefreshLocalization();
    }

    public event EventHandler? ContextChanging;

    public event EventHandler? NavigationActivated;

    public event EventHandler? ConnectionsRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveDirectory))]
    public partial string? RootDirectory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentWorkspaces))]
    public partial IReadOnlyList<RecentWorkspace> RecentWorkspaces { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchingRecentWorkspaces))]
    public partial IReadOnlyList<RecentWorkspace> VisibleRecentWorkspaces { get; set; } = [];

    public bool HasRecentWorkspaces
    {
        get
        {
            return RecentWorkspaces.Count > 0;
        }
    }

    public bool HasMatchingRecentWorkspaces
    {
        get
        {
            return VisibleRecentWorkspaces.Count > 0;
        }
    }

    [ObservableProperty]
    public partial string RecentSearch { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    public partial string Title { get; set; } = Localization.Workspace.DefaultTitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasObjectReferenceNavigation))]
    [NotifyPropertyChangedFor(nameof(CanOpenObjectReference))]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsConnectionEditorLoading))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoDiscoveredProjects))]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public partial bool IsDiscovering { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public partial bool IsProjectRefreshing { get; set; }

    public string ProjectRefreshTooltip
    {
        get
        {
            var last = SelectedProject?.Issues.FinishedAt;
            if (SelectedProject is { } project && _projectRefreshTimes.TryGetValue(project.Registration.ProjectStateId, out var refresh)
                && (last is null || refresh > last))
            {
                last = refresh;
            }

            return last is { } at ? Localization.Workspace.ProjectLastRefreshed(at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture))
                : Localization.Workspace.ProjectRefreshNever;
        }
    }

    public bool IsLoading
    {
        get
        {
            return IsBusy || IsProjectRefreshing || IsDiscovering || SelectedProject?.IsRefreshing == true
                || SelectedProject?.Issues.State == IssueSyncState.Pending;
        }
    }

    [ObservableProperty]
    public partial RepositoryPlatform RemoteProvider { get; set; } = RepositoryPlatform.GitHub;

    public IReadOnlyList<RepositoryPlatform> RemoteProviders { get; } = Enum.GetValues<RepositoryPlatform>();

    [ObservableProperty]
    public partial string RemoteAddress { get; set; } = "";

    [ObservableProperty]
    public partial string Token { get; set; } = "";

    [ObservableProperty]
    public partial string ConnectionName { get; set; } = "";

    [ObservableProperty]
    public partial ConnectionObservation? SettingsConnection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnectionList))]
    public partial bool ShowConnectionEditor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeviceChallenge))]
    [NotifyPropertyChangedFor(nameof(IsConnectionEditorLoading))]
    public partial GitHubDeviceSignInChallenge? DeviceChallenge { get; set; }

    public bool IsConnectionEditorLoading
    {
        get
        {
            return IsBusy && !HasDeviceChallenge;
        }
    }

    public bool HasDeviceChallenge
    {
        get
        {
            return DeviceChallenge is not null;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectionGitLab))]
    [NotifyPropertyChangedFor(nameof(ConnectButtonText))]
    public partial RepositoryPlatform ConnectionProvider { get; set; } = RepositoryPlatform.GitHub;

    [ObservableProperty]
    public partial string ConnectionServerAddress { get; set; } = "https://gitlab.com";

    public bool IsConnectionGitLab
    {
        get
        {
            return ConnectionProvider == RepositoryPlatform.GitLab;
        }
    }

    [ObservableProperty]
    public partial string LinkServerAddress { get; set; } = "https://gitlab.com";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteChoice))]
    [NotifyPropertyChangedFor(nameof(HasConnectableRemote))]
    [NotifyPropertyChangedFor(nameof(HasUnmanagedRemote))]
    public partial IReadOnlyList<GitRemote> Remotes { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(LinkProvider))]
    [NotifyPropertyChangedFor(nameof(ShowLinkServerAddress))]
    [NotifyPropertyChangedFor(nameof(LinkConnections))]
    [NotifyPropertyChangedFor(nameof(HasLinkConnections))]
    public partial GitRemote? SelectedRemote { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteChoice))]
    [NotifyPropertyChangedFor(nameof(LinkConnections))]
    [NotifyPropertyChangedFor(nameof(HasLinkConnections))]
    [NotifyPropertyChangedFor(nameof(ProjectConnections))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(HasConnections))]
    [NotifyPropertyChangedFor(nameof(ShowConnectionList))]
    [NotifyPropertyChangedFor(nameof(FilteredProjectConnections))]
    [NotifyPropertyChangedFor(nameof(HasConnectedProject))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(HeaderConnection))]
    public partial IReadOnlyList<ConnectionObservation> Connections { get; set; } = [];

    public bool ShowConnectionList
    {
        get
        {
            return HasConnections || !ShowConnectionEditor;
        }
    }

    public bool HasConnections
    {
        get
        {
            return Connections.Count > 0;
        }
    }

    [ObservableProperty]
    public partial ConnectionObservation? SelectedConnection { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProjects))]
    [NotifyPropertyChangedFor(nameof(HasNoDiscoveredProjects))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubtitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(HasScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(VisibleProjectGroups))]
    public partial IReadOnlyList<WorkspaceProjectGroup> Groups { get; set; } = [];

    [ObservableProperty]
    public partial object[] NavigationRoots { get; set; } = [];

    [ObservableProperty]
    public partial string NavigationSearch { get; set; } = "";

    [ObservableProperty]
    public partial object? SelectedNavigation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedGroup))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubtitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(HasScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(VisibleProjectGroups))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    public partial WorkspaceProjectGroup? SelectedGroup { get; set; }

    public bool HasProjects
    {
        get
        {
            return Groups.Count > 0;
        }
    }

    public bool HasNoDiscoveredProjects
    {
        get
        {
            return !IsDiscovering && !HasProjects;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(HasSelectedGroup))]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteSetup))]
    [NotifyPropertyChangedFor(nameof(HasConnectableRemote))]
    [NotifyPropertyChangedFor(nameof(HasUnmanagedRemote))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(ActiveDirectory))]
    [NotifyPropertyChangedFor(nameof(SelectedRepositoryUrl))]
    [NotifyPropertyChangedFor(nameof(UnmanagedRemoteMessage))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubtitle))]
    [NotifyPropertyChangedFor(nameof(ScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(HasScopeSubgroups))]
    [NotifyPropertyChangedFor(nameof(VisibleProjectGroups))]
    public partial WorkspaceProjectEntry? SelectedEntry { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject))]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(NeedsReconnect))]
    [NotifyPropertyChangedFor(nameof(ProjectConnections))]
    [NotifyPropertyChangedFor(nameof(FilteredProjectConnections))]
    [NotifyPropertyChangedFor(nameof(HasConnectedProject))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    [NotifyPropertyChangedFor(nameof(HeaderConnection))]
    [NotifyPropertyChangedFor(nameof(ReconnectButtonText))]
    [NotifyPropertyChangedFor(nameof(OpenIssueButtonText))]
    [NotifyPropertyChangedFor(nameof(SelectedRepositoryUrl))]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(ProjectRefreshTooltip))]
    public partial ProjectObservation? SelectedProject { get; set; }

    public bool HasProject
    {
        get
        {
            return SelectedProject is not null;
        }
    }

    public bool HasSelection
    {
        get
        {
            return SelectedEntry is not null;
        }
    }

    public bool HasUnlinkedProject
    {
        get
        {
            return HasSelection && !HasProject && !IsDiscovering;
        }
    }

    public bool NeedsRemoteSetup
    {
        get
        {
            return SelectedEntry?.Checkout is { HasConfiguredRemotes: false, };
        }
    }

    public bool HasConnectableRemote
    {
        get
        {
            return Remotes.Count > 0;
        }
    }

    public RepositoryPlatform LinkProvider
    {
        get
        {
            return SelectedRemote?.Platform ?? RepositoryPlatform.GitLab;
        }
    }

    public bool ShowLinkServerAddress
    {
        get
        {
            return LinkProvider == RepositoryPlatform.GitLab;
        }
    }

    public IReadOnlyList<ConnectionObservation> LinkConnections
    {
        get
        {
            return SelectedRemote is { } remote
                ? Connections.Where(item => _workspace.IsCompatibleConnection(remote, item.Connection)).ToArray()
                : [];
        }
    }

    public bool HasLinkConnections
    {
        get
        {
            return LinkConnections.Count > 0;
        }
    }

    public IReadOnlyList<ConnectionObservation> ProjectConnections
    {
        get
        {
            if (SelectedProject is not { } project)
            {
                return [];
            }

            var identity = project.Registration.Identity;
            return Connections
                .Where(item => item.Connection.Provider == identity.Provider && item.Connection.ApiBaseUri == identity.ApiBaseUri)
                .ToArray();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilteredProjectConnections))]
    public partial string ProjectConnectionSearch { get; set; } = "";

    public IReadOnlyList<ConnectionObservation> FilteredProjectConnections
    {
        get
        {
            return ProjectConnections.Where(item => item.DisplayName.Contains(ProjectConnectionSearch, StringComparison.OrdinalIgnoreCase)
                || item.Connection.LastKnownLogin.Contains(ProjectConnectionSearch, StringComparison.OrdinalIgnoreCase)
                || item.ServerLabel.Contains(ProjectConnectionSearch, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
    }

    public ConnectionObservation? HeaderConnection
    {
        get
        {
            return SelectedProject is { } project ? ProjectConnections.FirstOrDefault(item =>
                item.Connection.Id == project.Registration.ConnectionId
                && item.Connection.AccountId == project.Registration.ConnectionAccountId) : null;
        }
    }

    public bool HasConnectedProject
    {
        get
        {
            return HeaderConnection?.Connected == true && SelectedProject?.Issues.State != IssueSyncState.Disconnected;
        }
    }

    [RelayCommand]
    private void AddProjectConnection()
    {
        NewConnection();
        if (SelectedProject is { } project)
        {
            ConnectionProvider = project.Registration.Identity.Provider;
            ConnectionServerAddress = project.Registration.Identity.ApiBaseUri.AbsoluteUri;
        }

        ConnectionsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ChooseProjectConnectionAsync(ConnectionObservation? connection, CancellationToken cancellationToken)
    {
        if (connection is null || SelectedProject is not { } project || _switching || !ProjectConnections.Contains(connection))
        {
            return;
        }

        if (!connection.Connected)
        {
            EditConnection(connection);
            ConnectionsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        await _settingsSave.ConfigureAwait(true);
        if (SelectedProject is not { } current || current.Registration.Identity != project.Registration.Identity)
        {
            return;
        }

        var registration = current.Registration with
        {
            ConnectionId = connection.Connection.Id,
            ConnectionAccountId = connection.Connection.AccountId,
        };
        await RunAsync(() => _workspace.UpdateSettingsAsync(registration, cancellationToken)).ConfigureAwait(true);
        if (!string.IsNullOrEmpty(Status) || !HasConnectedProject || SelectedProjectTab < 3)
        {
            return;
        }

        SelectedProjectTab = 0;
    }

    private void QueueDefaultConnectionSelection()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_running || _switching || _applying || IsBusy || ChooseDefaultConnectionCommand.IsRunning
                || SelectedProject is null || HeaderConnection?.Connected == true
                || !ProjectConnections.Any(item => item.Connected && !_defaultConnectionAttempts.Contains(item.Connection.Id)))
            {
                return;
            }

            ChooseDefaultConnectionCommand.Execute(null);
        });
    }

    [RelayCommand]
    private async Task ChooseDefaultConnectionAsync(CancellationToken cancellationToken)
    {
        if (SelectedProject is not { } project || HeaderConnection?.Connected == true)
        {
            return;
        }

        var stateId = project.Registration.ProjectStateId;
        var generation = _workspaceGeneration;
        var candidates = ProjectConnections.Where(item => item.Connected
            && !_defaultConnectionAttempts.Contains(item.Connection.Id)).ToArray();
        await RunAsync(async () =>
        {
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (generation != _workspaceGeneration || SelectedProject?.Registration.ProjectStateId != stateId)
                {
                    return;
                }

                _defaultConnectionAttempts.Add(candidate.Connection.Id);
                var registration = project.Registration with
                {
                    ConnectionId = candidate.Connection.Id,
                    ConnectionAccountId = candidate.Connection.AccountId,
                };
                try
                {
                    await _workspace.UpdateSettingsAsync(registration, cancellationToken).ConfigureAwait(true);
                    return;
                }
                catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
                    or UnauthorizedAccessException or InvalidDataException or HttpRequestException)
                {
                    // Continue with the next compatible account if this account cannot access the repository.
                }
            }
        }).ConfigureAwait(true);
        if (generation != _workspaceGeneration || SelectedProject?.Registration.ProjectStateId != stateId
            || !HasConnectedProject || SelectedProjectTab != 3)
        {
            return;
        }

        SelectedProjectTab = 0;
    }

    public string ConnectButtonText
    {
        get
        {
            return IsConnectionGitLab ? Localization.Connection.ConnectGitLab : Localization.Connection.ConnectGitHub;
        }
    }

    public string ReconnectButtonText
    {
        get
        {
            return SelectedProject?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                ? Localization.Issues.ReconnectGitLab
                : Localization.Issues.ReconnectGitHub;
        }
    }

    public string OpenIssueButtonText
    {
        get
        {
            return SelectedProject?.Registration.Identity.Provider == RepositoryPlatform.GitLab
                ? Localization.Issues.OpenOnGitLab
                : Localization.Issues.OpenOnGitHub;
        }
    }

    public bool HasUnmanagedRemote
    {
        get
        {
            return HasUnlinkedProject && !NeedsRemoteSetup && !HasConnectableRemote;
        }
    }

    public string UnmanagedRemoteMessage
    {
        get
        {
            return SelectedEntry?.Checkout is { Remotes.Count: 0, HasOtherRemotes: true, }
                ? Localization.Workspace.UnrecognizedRemote
                : Localization.Workspace.PendingProviderRemote;
        }
    }

    private bool IsValidLinkConnection(ConnectionObservation? candidate)
    {
        return candidate is not null && LinkConnections.Any(item => item.Connection.Id == candidate.Connection.Id);
    }

    public bool HasSelectedGroup
    {
        get
        {
            return SelectedGroup is not null && SelectedEntry is null;
        }
    }

    public string ScopeTitle
    {
        get
        {
            return SelectedEntry is { RelativePath: ".", FullName: null, } ? Title
                : SelectedEntry?.Name ?? (HasSelectedGroup ? SelectedGroup!.Name : Title);
        }
    }

    public string ScopeSubtitle
    {
        get
        {
            if (HasSelectedGroup)
            {
                return $"{SelectedGroup!.Tooltip} · {FormatProjectCount(SelectedGroup.ProjectCount)}";
            }

            if (!HasSelection && HasProjects)
            {
                return FormatProjectCount(AllEntries.Count());
            }

            return "";
        }
    }

    public IReadOnlyList<WorkspaceScopeChild> ScopeSubgroups
    {
        get
        {
            if (HasSelection)
            {
                return [];
            }

            var children = SelectedGroup?.Subgroups ?? Groups;
            return children.Select(group => new WorkspaceScopeChild(group.Name, group.Icon,
                $"{group.Tooltip} · {FormatProjectCount(group.ProjectCount)}",
                new RelayCommand(() => SelectGroup(group)))).ToArray();
        }
    }

    public bool HasScopeSubgroups
    {
        get
        {
            return ScopeSubgroups.Count > 0;
        }
    }

    public IReadOnlyList<WorkspaceProjectGroup> VisibleProjectGroups
    {
        get
        {
            if (HasSelection)
            {
                return [];
            }

            var groups = SelectedGroup is not null
                ? SelectedGroup.AllGroups
                : Groups.SelectMany(group => group.AllGroups);
            return groups.Where(group => group.Projects.Count > 0).ToArray();
        }
    }

    public bool CanUseActiveContext
    {
        get
        {
            if (HasSelection)
            {
                return HasProject;
            }

            if (SelectedGroup is not null)
            {
                return SelectedGroup.AllProjects.Any(entry => entry.Project is not null);
            }

            return AllEntries.Any(entry => entry.Project is not null);
        }
    }

    public bool CanRelink
    {
        get
        {
            return SelectedRemote is { } remote && LinkConnections.Any(item => item.Connected)
                && AllEntries
                    .Any(entry => entry.Project?.Registration.LastKnownFullName == remote.FullName
                        && entry.RelativePath != SelectedEntry?.RelativePath);
        }
    }

    private IEnumerable<WorkspaceProjectEntry> AllEntries
    {
        get
        {
            return Groups.SelectMany(group => group.AllProjects);
        }
    }

    public bool NeedsRemoteChoice
    {
        get
        {
            return Remotes.Count > 1;
        }
    }

    public bool NeedsReconnect
    {
        get
        {
            return SelectedProject?.Issues.State == IssueSyncState.Disconnected;
        }
    }

    public string? ActiveDirectory
    {
        get
        {
            return RootDirectory is { } root && SelectedEntry is { } entry
                ? Path.GetFullPath(entry.RelativePath, root)
                : RootDirectory;
        }
    }

    public Uri? SelectedRepositoryUrl
    {
        get
        {
            return WorkspaceNavigationBuilder.GetRepositoryUrl(SelectedEntry);
        }
    }

    [ObservableProperty]
    public partial bool ShowManagement { get; set; } = true;

    [ObservableProperty]
    public partial string Search { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ObservedIssue> VisibleIssues { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenIssueDetail))]
    [NotifyPropertyChangedFor(nameof(CanPrepareIssues))]
    public partial ObservedIssue? SelectedIssue { get; set; }

    [ObservableProperty]
    public partial string IssueStatus { get; set; } = Localization.Issues.NoProjectSelected;

    [ObservableProperty]
    public partial string GuidanceStatus { get; set; } = Localization.Setup.NeedsVerification;

    [ObservableProperty]
    public partial string TargetBranch { get; set; } = "";

    [ObservableProperty]
    public partial string Interval { get; set; } =
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial ConnectionObservation? ProjectConnection { get; set; }

    [ObservableProperty]
    public partial AssigneeMode AssigneeMode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<AssigneeMode>> AssigneeModeOptions { get; set; } = CreateAssigneeModeOptions();

    [ObservableProperty]
    public partial LocalizedOption<AssigneeMode>? SelectedAssigneeMode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceChoice> Assignees { get; set; } = [];

    [ObservableProperty]
    public partial WorkspaceChoice? SelectedAssignee { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceLabelOption> Labels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<WorkspaceChoice> Milestones { get; set; } = [];

    [ObservableProperty]
    public partial WorkspaceChoice? SelectedMilestone { get; set; }

    public void RefreshLocalization()
    {
        var previousApplying = _applying;
        _applying = true;
        try
        {
            var modes = CreateAssigneeModeOptions();
            AssigneeModeOptions = modes;
            SelectedAssigneeMode = modes.FirstOrDefault(item => item.Value == AssigneeMode) ?? modes[0];

            if (!IsOpen)
            {
                Title = Localization.Workspace.DefaultTitle;
            }

            if (SelectedProject is null)
            {
                IssueStatus = SelectedEntry?.Checkout?.Diagnostic
                    ?? (Remotes.Count == 0 ? Localization.Issues.NoProjectSelected : Localization.Workspace.ConnectProviderToSync);
            }
            else
            {
                ApplySettings(SelectedProject);
            }

            OnPropertyChanged(nameof(UnmanagedRemoteMessage));
            OnPropertyChanged(nameof(ConnectButtonText));
            OnPropertyChanged(nameof(ReconnectButtonText));
            OnPropertyChanged(nameof(OpenIssueButtonText));
            OnPropertyChanged(nameof(ProjectRefreshTooltip));
            if (IsOpen)
            {
                ApplyState();
            }

            OnPropertyChanged(nameof(ScopeTitle));
            OnPropertyChanged(nameof(ScopeSubtitle));
            OnPropertyChanged(nameof(ScopeSubgroups));
            OnPropertyChanged(nameof(HasScopeSubgroups));
            OnPropertyChanged(nameof(VisibleProjectGroups));
            RefreshTaskLocalization();
            RefreshIssueLocalization();
        }
        finally
        {
            _applying = previousApplying;
        }
    }

    private static LocalizedOption<AssigneeMode>[] CreateAssigneeModeOptions()
    {
        return
        [
            new(AssigneeMode.ConnectedAccount, Localization.ProjectSettings.AssigneeConnectedAccount),
            new(AssigneeMode.SpecificAccount, Localization.ProjectSettings.SpecificAccountPlaceholder),
            new(AssigneeMode.Any, Localization.ProjectSettings.AssigneeAny),
        ];
    }

    public string ResolveActiveDirectory()
    {
        if (_switching)
        {
            throw new InvalidOperationException(Localization.Workspace.WaitWorkspaceOpen);
        }

        return _workspace.ResolveExecutionDirectory(SelectedEntry?.RelativePath);
    }

    public async Task MonitorAsync(CancellationToken cancellationToken)
    {
        _windowCancellation = cancellationToken;
        _running = true;
        _workspace.StateChanged += OnWorkspaceChanged;
        try
        {
            ApplyState();
            await ReadRecentsAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                await _workspace.LoadConnectionsAsync(cancellationToken).ConfigureAwait(true);
                ApplyState();
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                Status = exception.Message;
            }

            await _workspace.MonitorAsync(cancellationToken).ConfigureAwait(true);
        }
        finally
        {
            _workspace.StateChanged -= OnWorkspaceChanged;
            _running = false;
            ChooseDefaultConnectionCommand.Cancel();
            await (ChooseDefaultConnectionCommand.ExecutionTask ?? Task.CompletedTask).ConfigureAwait(true);
            await _settingsSave.ConfigureAwait(true);
            await _workspace.CloseAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public async Task OpenFolderAsync(string path)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        ChooseDefaultConnectionCommand.Cancel();
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await _settingsSave.ConfigureAwait(true);
            _workspaceGeneration++;
            ResetNavigation(true);
            Status = "";
            try
            {
                await _workspace.OpenAsync(path, _windowCancellation).ConfigureAwait(true);
                ApplyState();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
                or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
            {
                Status = exception.Message;
            }

            if (_windowCancellation.IsCancellationRequested)
            {
                return;
            }

            await ReadRecentsAsync(_windowCancellation).ConfigureAwait(true);
            var entries = AllEntries.ToArray();
            if (entries.Length == 1 && SelectedEntry is null && SelectedGroup is null)
            {
                SelectEntry(entries[0]);
            }
        }
        finally
        {
            _switching = false;
            QueueDefaultConnectionSelection();
        }
    }

    [RelayCommand]
    private async Task CloseWorkspaceAsync(CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        ChooseDefaultConnectionCommand.Cancel();
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await _settingsSave.ConfigureAwait(true);
            _workspaceGeneration++;
            await RunAsync(() => _workspace.CloseAsync(cancellationToken)).ConfigureAwait(true);
            ResetNavigation(true);
        }
        finally
        {
            _switching = false;
            QueueDefaultConnectionSelection();
        }
    }

    [RelayCommand]
    private async Task ForgetRecentAsync(RecentWorkspace recent, CancellationToken cancellationToken)
    {
        await RunAsync(() => _workspace.ForgetRecentWorkspaceAsync(recent.Path, cancellationToken)).ConfigureAwait(true);
        await ReadRecentsAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DiscoverAsync(CancellationToken cancellationToken)
    {
        await RunAsync(() => _workspace.DiscoverAsync(cancellationToken)).ConfigureAwait(true);
    }

    [RelayCommand]
    private void ManageWorkspace()
    {
        ResetNavigation(false);
    }

    [RelayCommand]
    private void ManageConnections()
    {
        ShowConnectionEditor = false;
        if (SelectedProject is { } project)
        {
            SettingsConnection = ProjectConnections.FirstOrDefault(item => item.Connection.Id == project.Registration.ConnectionId
                && item.Connection.AccountId == project.Registration.ConnectionAccountId);
            if (SettingsConnection is null)
            {
                ConnectionProvider = project.Registration.Identity.Provider;
                ConnectionServerAddress = project.Registration.Identity.ApiBaseUri.AbsoluteUri;
            }
        }
        else if (SelectedEntry is not null)
        {
            SettingsConnection = IsValidLinkConnection(SelectedConnection) ? SelectedConnection : null;
            if (SettingsConnection is null)
            {
                ConnectionProvider = LinkProvider;
                ConnectionServerAddress = LinkServerAddress;
            }
        }

        if (SettingsConnection is null)
        {
            ConnectionName = "";
            Token = "";
            ShowConnectionEditor = true;
        }

        ConnectionsRequested?.Invoke(this, EventArgs.Empty);
    }

    partial void OnRecentSearchChanged(string value)
    {
        FilterRecents();
    }

    private async Task ReadRecentsAsync(CancellationToken cancellationToken)
    {
        try
        {
            RecentWorkspaces = await _workspace.ReadRecentWorkspacesAsync(cancellationToken).ConfigureAwait(true);
            FilterRecents();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
            or ArgumentException)
        {
            Status = Localization.Workspace.RecentLoadError;
        }
    }

    private void FilterRecents()
    {
        VisibleRecentWorkspaces = RecentWorkspaces.Where(item => item.Name.Contains(RecentSearch, StringComparison.OrdinalIgnoreCase)
            || item.Path.Contains(RecentSearch, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    [RelayCommand]
    private async Task ConfigureRemoteAsync(CancellationToken cancellationToken)
    {
        if (_switching || RootDirectory is not { } root || SelectedEntry is not { } entry)
        {
            return;
        }

        await RunAsync(() => _workspace.ConfigureRemoteAsync(root, entry.RelativePath, RemoteProvider, RemoteAddress, cancellationToken))
            .ConfigureAwait(true);
        if (!string.IsNullOrEmpty(Status))
        {
            return;
        }

        RemoteAddress = "";
    }

    [RelayCommand]
    private void NewConnection()
    {
        SettingsConnection = null;
        ConnectionName = "";
        Token = "";
        ConnectionProvider = RepositoryPlatform.GitHub;
        ConnectionServerAddress = "https://gitlab.com";
        ShowConnectionEditor = true;
    }

    [RelayCommand]
    private void EditConnection(ConnectionObservation? connection)
    {
        if (connection is null)
        {
            return;
        }

        SettingsConnection = connection;
        Token = "";
        ShowConnectionEditor = true;
    }

    [RelayCommand]
    private void ChooseConnectionProvider(RepositoryPlatform provider)
    {
        ConnectionProvider = provider;
        Token = "";
    }

    [RelayCommand]
    private void CancelConnectionEditor()
    {
        CancelGitHubSignIn();
        Token = "";
        ShowConnectionEditor = false;
    }

    [RelayCommand]
    private async Task LinkRepositoryAsync(CancellationToken cancellationToken)
    {
        if (_switching || RootDirectory is null || SelectedEntry is null || SelectedRemote is null)
        {
            return;
        }

        if (SelectedConnection is { Connected: true, } && IsValidLinkConnection(SelectedConnection))
        {
            await RegisterCoreAsync(false, cancellationToken).ConfigureAwait(true);
            return;
        }

        ManageConnections();
    }

    [RelayCommand]
    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        var serverAddress = IsConnectionGitLab ? ConnectionServerAddress : null;
        await ConnectCoreAsync(null, ConnectionProvider, serverAddress, cancellationToken).ConfigureAwait(true);
    }

    private async Task ConnectCoreAsync(Guid? reconnect, RepositoryPlatform provider,
        string? serverAddress, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        var token = Token;
        Token = "";
        var previousConnections = Connections.Select(item => item.Connection.Id).ToHashSet();
        var accountProgress = provider == RepositoryPlatform.GitLab
            ? Localization.Workspace.VerifyingGitLabAccount
            : Localization.Connection.GitHubBrowserSignIn;
        if (provider == RepositoryPlatform.GitHub)
        {
            var progress = new Progress<GitHubDeviceSignInChallenge>(challenge =>
            {
                if (cancellationToken.IsCancellationRequested || !IsBusy)
                {
                    return;
                }

                DeviceChallenge = challenge;
            });
            try
            {
                await RunAsync(() => _workspace.SignInWithGitHubAsync(progress, false, reconnect,
                    reconnect is null ? ConnectionName : null, cancellationToken, deferSynchronization: true), accountProgress)
                    .ConfigureAwait(true);
            }
            finally
            {
                DeviceChallenge = null;
            }
        }
        else
        {
            await RunAsync(() => _workspace.ConnectAsync(
                token, false, reconnect, cancellationToken, null, provider, serverAddress,
                reconnect is null ? ConnectionName : null), accountProgress)
                .ConfigureAwait(true);
        }

        if (Connections.FirstOrDefault(item => !previousConnections.Contains(item.Connection.Id)) is { } added)
        {
            SettingsConnection = added;
        }

        if (!string.IsNullOrEmpty(Status))
        {
            return;
        }

        ShowConnectionEditor = false;
    }

    [RelayCommand]
    private void CancelGitHubSignIn()
    {
        ConnectCommand.Cancel();
        ReconnectCommand.Cancel();
        DeviceChallenge = null;
    }

    [RelayCommand]
    private async Task ReconnectAsync(CancellationToken cancellationToken)
    {
        if (SettingsConnection is not { } connection)
        {
            return;
        }

        await ConnectCoreAsync(connection.Connection.Id, connection.Connection.Provider, null, cancellationToken)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RenameConnectionAsync(CancellationToken cancellationToken)
    {
        if (SettingsConnection is not { } connection)
        {
            return;
        }

        await RunAsync(() => _workspace.RenameConnectionAsync(connection.Connection.Id, ConnectionName, cancellationToken))
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RemoveConnectionAsync(ConnectionObservation? connection, CancellationToken cancellationToken)
    {
        connection ??= SettingsConnection;
        if (connection is null)
        {
            return;
        }

        await RunAsync(() => _workspace.RemoveConnectionAsync(connection.Connection.Id, cancellationToken)).ConfigureAwait(true);
        if (!string.IsNullOrEmpty(Status) || SettingsConnection is not null)
        {
            return;
        }

        ShowConnectionEditor = false;
    }

    partial void OnSettingsConnectionChanged(ConnectionObservation? value)
    {
        if (!_applying)
        {
            ShowConnectionEditor = false;
            Token = "";
        }

        if (value is null)
        {
            return;
        }

        ConnectionName = value.DisplayName;
        ConnectionProvider = value.Connection.Provider;
        ConnectionServerAddress = value.Connection.ApiBaseUri.AbsoluteUri;
    }

#pragma warning disable RCS1231 // AsyncRelayCommand requires CancellationToken by value.
    [RelayCommand]
    private Task RelinkAsync(CancellationToken cancellationToken)
    {
        return RegisterCoreAsync(true, cancellationToken);
    }

#pragma warning restore RCS1231
    [RelayCommand]
    private Task RemoveAsync(CancellationToken cancellationToken)
    {
        return SelectedProject is { } project
            ? RunAsync(() => _workspace.RemoveAsync(project.Registration.Identity, cancellationToken))
            : Task.CompletedTask;
    }

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (SelectedProject is not { } project)
        {
            return;
        }

        var stateId = project.Registration.ProjectStateId;
        IsProjectRefreshing = true;
        try
        {
            await _workspace.RefreshAsync(project.Registration.Identity, cancellationToken).ConfigureAwait(true);
            ApplyState();
            if (SelectedProject?.Registration.ProjectStateId != stateId)
            {
                return;
            }

            await Task.WhenAll(LoadTaskDataAsync(), LoadManagedIssueDataAsync(), LoadReviewDataAsync()).ConfigureAwait(true);
            if (!cancellationToken.IsCancellationRequested)
            {
                _projectRefreshTimes[stateId] = DateTimeOffset.UtcNow;
                OnPropertyChanged(nameof(ProjectRefreshTooltip));
                Status = "";
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
        {
            if (SelectedProject?.Registration.ProjectStateId == stateId && !cancellationToken.IsCancellationRequested)
            {
                Status = exception.Message;
            }
        }
        finally
        {
            IsProjectRefreshing = false;
        }
    }

    public IReadOnlyList<WorkspaceProjectGroup> GetAncestorGroups(WorkspaceProjectGroup group)
    {
        return WorkspaceNavigationBuilder.GetAncestors(Groups, group);
    }

    [RelayCommand]
    private void SelectGroup(WorkspaceProjectGroup group)
    {
        SelectGroupCore(group);
        NavigationActivated?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SelectProject(ProjectObservation project)
    {
        var entry = AllEntries.FirstOrDefault(item => item.Project?.Registration.Identity == project.Registration.Identity)
            ?? WorkspaceNavigationBuilder.CreateEntry(null, project);
        SelectEntryCore(entry);
        NavigationActivated?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void SelectEntry(WorkspaceProjectEntry entry)
    {
        SelectEntryCore(entry);
        NavigationActivated?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedNavigationChanged(object? value)
    {
        if (_applying || _synchronizingNavigation)
        {
            return;
        }

        switch (value)
        {
            case WorkspaceProjectGroup group:
                SelectGroupCore(group);
                NavigationActivated?.Invoke(this, EventArgs.Empty);
                break;
            case WorkspaceProjectEntry entry:
                SelectEntryCore(entry);
                NavigationActivated?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void SelectGroupCore(WorkspaceProjectGroup group)
    {
        WithNavigationSync(() =>
        {
            SelectedEntry = null;
            SelectedGroup = group;
            SelectedNavigation = group;
        });
        ShowManagement = true;
    }

    private void SelectEntryCore(WorkspaceProjectEntry entry)
    {
        WithNavigationSync(() =>
        {
            SelectedGroup = WorkspaceNavigationBuilder.FindOwnerGroup(Groups, entry);
            SelectedEntry = entry;
            SelectedNavigation = entry;
        });
        RemoteAddress = "";
        RemoteProvider = RepositoryPlatform.GitHub;
        ShowManagement = false;
        if (SelectedProject is not { } project || !HasConnectedProject)
        {
            return;
        }

        _ = RefreshSelectedIfDueAsync(project.Registration.Identity);
    }

    private async Task RefreshSelectedIfDueAsync(RepositoryIdentity identity)
    {
        try
        {
            await _workspace.RefreshIfDueAsync(identity, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException
            or UnauthorizedAccessException or HttpRequestException)
        {
            if (SelectedProject?.Registration.Identity == identity)
            {
                Status = exception.Message;
            }
        }
    }

    partial void OnNavigationSearchChanged(string value)
    {
        RebuildNavigationRoots();
    }

    partial void OnSelectedRemoteChanged(GitRemote? value)
    {
        if (value is not null && (value.Platform ?? RepositoryPlatform.GitLab) == RepositoryPlatform.GitLab)
        {
            LinkServerAddress = WorkspaceNavigationBuilder.InferServerAddress(value);
        }

        if (!_applying)
        {
            SelectedConnection = LinkConnections.Count == 1 ? LinkConnections[0] : null;
        }
    }

    partial void OnSelectedEntryChanged(WorkspaceProjectEntry? value)
    {
        RefreshSelectedEntryState(value, _applying);
    }

    private void RefreshSelectedEntryState(WorkspaceProjectEntry? value, bool preserveRemote)
    {
        var previousRemote = preserveRemote ? SelectedRemote : null;
        SelectedProject = value?.Project;
        var nextRemotes = value?.Checkout?.Remotes.ToArray() ?? Array.Empty<GitRemote>();
        if (!Remotes.SequenceEqual(nextRemotes))
        {
            Remotes = nextRemotes;
        }

        SelectedRemote = Remotes.FirstOrDefault(item => item == previousRemote)
            ?? Remotes.FirstOrDefault(item => item.Name == "origin") ?? (Remotes.Count == 1 ? Remotes[0] : null);
        if (SelectedProject is not null)
        {
            return;
        }

        IssueStatus = value?.Checkout?.Diagnostic
            ?? (Remotes.Count == 0 ? "" : Localization.Workspace.ConnectProviderToSync);
    }

    partial void OnSelectedProjectChanged(ProjectObservation? oldValue, ProjectObservation? newValue)
    {
        var value = newValue;
        if (!_applying)
        {
            ApplySettings(value);
        }

        var scopeChanged = oldValue?.Registration.Identity != value?.Registration.Identity
            || oldValue?.Registration.ProjectStateId != value?.Registration.ProjectStateId;
        if (scopeChanged)
        {
            ChooseDefaultConnectionCommand.Cancel();
            RefreshCommand.Cancel();
            _defaultConnectionAttempts.Clear();
            ProjectConnectionSearch = "";
            TaskSearch = "";
            ReviewSearch = "";
            PreparationSelection = [];
            ClearTaskData();
            ClearManagedIssueData();
            ClearReviewData();
            PreparationMessage = "";
        }

        EnsureConnectedProjectTab();
        QueueDefaultConnectionSelection();
        if (scopeChanged || !ReferenceEquals(oldValue?.Issues.Issues, value?.Issues.Issues)
            || !ReferenceEquals(oldValue?.Issues.Choices, value?.Issues.Choices))
        {
            IssueQueryOptions = IssueQuery.Options(value?.Issues);
            IssueQueryChips = IssueQuery.Chips(Search, IssueQueryOptions);
        }

        if (scopeChanged || !ReferenceEquals(oldValue?.Issues, value?.Issues)
            || oldValue?.Registration.ConnectionId != value?.Registration.ConnectionId)
        {
            FilterIssues();
        }

        OnPropertyChanged(nameof(CanPrepareIssues));
        OnPropertyChanged(nameof(CanQueueTask));
        OnPropertyChanged(nameof(CanRetryPreparation));
        if (scopeChanged)
        {
            _ = LoadTaskDataAsync();
            _ = LoadManagedIssueDataAsync();
            _ = LoadReviewDataAsync();
        }
        else if (!IsProjectRefreshing && ((value?.Issues.FinishedAt is { } finishedAt && oldValue?.Issues.FinishedAt != finishedAt)
            || oldValue?.Registration.ConnectionId != value?.Registration.ConnectionId))
        {
            _ = LoadTaskDataAsync();
            _ = LoadManagedIssueDataAsync();
            _ = LoadReviewDataAsync();
        }
    }

    [ObservableProperty]
    public partial IReadOnlyList<IssueQueryOption> IssueQueryOptions { get; set; } = IssueQuery.Options(null);

    [ObservableProperty]
    public partial IReadOnlyList<IssueQueryChip> IssueQueryChips { get; set; } = [];

    partial void OnSearchChanged(string value)
    {
        IssueQueryChips = IssueQuery.Chips(value, IssueQueryOptions);
        FilterIssues();
    }

    partial void OnTargetBranchChanged(string value)
    {
        SaveSettings();
    }

    partial void OnIntervalChanged(string value)
    {
        SaveSettings();
    }

    partial void OnProjectConnectionChanged(ConnectionObservation? value)
    {
        SaveSettings();
    }

    partial void OnConnectionsChanged(IReadOnlyList<ConnectionObservation> value)
    {
        _defaultConnectionAttempts.Clear();
        EnsureConnectedProjectTab();
        QueueDefaultConnectionSelection();
    }

    partial void OnIsBusyChanged(bool value)
    {
        if (value)
        {
            return;
        }

        QueueDefaultConnectionSelection();
    }

    partial void OnSelectedProjectTabChanged(int value)
    {
        EnsureConnectedProjectTab();
    }

    private void EnsureConnectedProjectTab()
    {
        if (SelectedProject is null || HasConnectedProject || SelectedProjectTab is < 0 or >= 3)
        {
            return;
        }

        SelectedProjectTab = 3;
    }

    partial void OnAssigneeModeChanged(AssigneeMode value)
    {
        if (!_applying)
        {
            SelectedAssigneeMode = AssigneeModeOptions.FirstOrDefault(item => item.Value == value);
        }

        SaveSettings();
    }

    partial void OnSelectedAssigneeModeChanged(LocalizedOption<AssigneeMode>? value)
    {
        if (!_applying && value is not null && AssigneeMode != value.Value)
        {
            AssigneeMode = value.Value;
        }
    }

    partial void OnSelectedAssigneeChanged(WorkspaceChoice? value)
    {
        SaveSettings();
    }

    partial void OnSelectedMilestoneChanged(WorkspaceChoice? value)
    {
        SaveSettings();
    }

    private Task RegisterCoreAsync(bool relink, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return Task.CompletedTask;
        }

        var generation = _workspaceGeneration;
        var progress = LinkProvider == RepositoryPlatform.GitLab
            ? Localization.Workspace.VerifyingGitLabAccess
            : Localization.Workspace.VerifyingGitHubAccess;
        return RunAsync(async () =>
        {
            var remote = SelectedRemote ?? throw new InvalidOperationException("Inspect the checkout and select a remote.");
            var connection = SelectedConnection ?? throw new InvalidOperationException("Select a connection.");
            var root = RootDirectory ?? throw new InvalidOperationException("Open a workspace first.");
            var entry = SelectedEntry ?? throw new InvalidOperationException("Select a checkout.");
            var selection = new WorkspaceRemoteSelection(root, entry.RelativePath, remote.Name, remote.FullName);
            var identity = await _workspace.RegisterAsync(Path.GetFullPath(entry.RelativePath, root), remote.Name,
                    connection.Connection.Id, relink, cancellationToken, selection)
                .ConfigureAwait(true);
            if (generation != _workspaceGeneration)
            {
                return;
            }

            ApplyState();
            var selected = AllEntries
                .FirstOrDefault(item => item.Project?.Registration.Identity == identity);
            if (selected is null)
            {
                return;
            }

            SelectEntry(selected);
        }, progress);
    }

    private async Task RunAsync(Func<Task> action, string progress = "")
    {
        IsBusy = true;
        Status = progress;
        try
        {
            await action().ConfigureAwait(true);
            Status = "";
            ApplyState();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
        {
            Status = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnWorkspaceChanged(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_running)
            {
                return;
            }

            ApplyState();
        });
    }

    private void ApplyState()
    {
        var state = _workspace.State;
        var connectionId = SelectedConnection?.Connection.Id;
        var settingsConnectionId = SettingsConnection?.Connection.Id;
        var selectedPath = SelectedEntry?.RelativePath;
        var selectedGroupKey = SelectedEntry is null ? SelectedGroup?.Key : null;
        _applying = true;
        _synchronizingNavigation = true;
        try
        {
            RootDirectory = state.Root;
            IsOpen = state.Root is not null;
            IsDiscovering = state.IsDiscovering;
            Title = state.Root is { } root
                ? Path.GetFileName(Path.TrimEndingDirectorySeparator(root))
                : Localization.Workspace.DefaultTitle;
            var connectionsChanged = !Connections.SequenceEqual(state.Connections);
            if (connectionsChanged)
            {
                Connections = state.Connections;
            }

            var availableConnections = !ShowManagement && HasUnlinkedProject ? LinkConnections : Connections;
            SelectedConnection = availableConnections.FirstOrDefault(item => item.Connection.Id == connectionId)
                ?? (availableConnections.Count == 1 ? availableConnections[0] : null);
            SettingsConnection = Connections.FirstOrDefault(item => item.Connection.Id == settingsConnectionId);
            var entries = state.DiscoveredCheckouts.Select(checkout =>
            {
                var project = state.Projects.FirstOrDefault(item => item.Registration.CheckoutPath == checkout.RelativePath);
                return WorkspaceNavigationBuilder.CreateEntry(checkout, project);
            }).ToList();
            entries.AddRange(state.Projects.Where(project => entries.All(entry
                => entry.Project?.Registration.Identity != project.Registration.Identity))
                .Select(project => WorkspaceNavigationBuilder.CreateEntry(null, project)));
            var rootGroups = WorkspaceNavigationBuilder.BuildGroups(entries);
            if (WorkspaceNavigationBuilder.HasSameStructure(Groups, rootGroups))
            {
                var previousCheckout = SelectedEntry?.Checkout;
                var previousProject = SelectedEntry?.Project;
                WorkspaceNavigationBuilder.UpdateObservations(Groups, rootGroups);
                OnPropertyChanged(nameof(CanUseActiveContext));
                OnPropertyChanged(nameof(CanRelink));
                if (SelectedEntry is not null && (connectionsChanged || !Equals(previousCheckout, SelectedEntry.Checkout)
                        || !Equals(previousProject, SelectedEntry.Project)))
                {
                    RefreshSelectedEntryState(SelectedEntry, true);
                    ApplySettings(SelectedProject);
                    OnPropertyChanged(nameof(SelectedRepositoryUrl));
                }

                return;
            }

            Groups = rootGroups;
            var allEntries = rootGroups.SelectMany(group => group.AllProjects).ToArray();
            var nextEntry = selectedPath is not null
                ? allEntries.FirstOrDefault(item => string.Equals(item.RelativePath, selectedPath, StringComparison.Ordinal))
                : null;
            if (selectedPath is null && IsDiscovering && selectedGroupKey is null)
            {
                nextEntry = allEntries.FirstOrDefault(item => item.RelativePath == ".");
            }

            SelectedGroup = ResolveSelectedGroup(rootGroups, nextEntry, selectedGroupKey);
            SelectedEntry = nextEntry;
            RebuildNavigationRootsCore();
            ShowManagement = SelectedEntry is null;

            ApplySettings(SelectedProject);
        }
        finally
        {
            _synchronizingNavigation = false;
            _applying = false;
        }
    }

    private void RebuildNavigationRoots()
    {
        WithNavigationSync(RebuildNavigationRootsCore);
    }

    private void ResetNavigation(bool clearSearch)
    {
        WithNavigationSync(() =>
        {
            if (clearSearch)
            {
                NavigationSearch = "";
            }

            SelectedGroup = null;
            SelectedEntry = null;
            SelectedNavigation = null;
        });
        ShowManagement = true;
    }

    private void WithNavigationSync(Action update)
    {
        _synchronizingNavigation = true;
        try
        {
            update();
        }
        finally
        {
            _synchronizingNavigation = false;
        }
    }

    private void RebuildNavigationRootsCore()
    {
        var visibleGroups = WorkspaceNavigationBuilder.FilterGroups(Groups, NavigationSearch);
        NavigationRoots = visibleGroups.Cast<object>().ToArray();
        if (SelectedEntry is { } entry)
        {
            SelectedNavigation = visibleGroups.SelectMany(group => group.AllProjects)
                .FirstOrDefault(item => string.Equals(item.RelativePath, entry.RelativePath, StringComparison.Ordinal));
            return;
        }

        if (SelectedGroup is { } selectedGroup)
        {
            SelectedNavigation = visibleGroups.SelectMany(group => group.AllGroups)
                .FirstOrDefault(group => string.Equals(group.Key, selectedGroup.Key, StringComparison.OrdinalIgnoreCase));
            return;
        }

        SelectedNavigation = null;
    }

    private static WorkspaceProjectGroup? ResolveSelectedGroup(IReadOnlyList<WorkspaceProjectGroup> rootGroups,
        WorkspaceProjectEntry? nextEntry, string? selectedGroupKey)
    {
        if (nextEntry is not null)
        {
            return WorkspaceNavigationBuilder.FindOwnerGroup(rootGroups, nextEntry);
        }

        return selectedGroupKey is not null
            ? rootGroups.SelectMany(group => group.AllGroups)
                .FirstOrDefault(group => string.Equals(group.Key, selectedGroupKey, StringComparison.OrdinalIgnoreCase))
            : null;
    }

    private static string FormatProjectCount(int count)
    {
        return count == 1
            ? Localization.Workspace.SingleProjectCount
            : Localization.Workspace.MultipleProjectsCount(count.ToString(CultureInfo.CurrentCulture));
    }

    private void ApplySettings(ProjectObservation? project)
    {
        if (project is null)
        {
            return;
        }

        var previous = _applying;
        _applying = true;
        try
        {
            var registration = project.Registration;
            var intake = registration.Intake;
            TargetBranch = registration.TargetBranchOverride ?? "";
            Interval = registration.IssueSyncIntervalSeconds.ToString(CultureInfo.InvariantCulture);
            ProjectConnection = ProjectConnections.FirstOrDefault(item => item.Connection.Id == registration.ConnectionId
                && item.Connection.AccountId == registration.ConnectionAccountId);
            AssigneeMode = intake.AssigneeMode;
            SelectedAssigneeMode = AssigneeModeOptions.FirstOrDefault(item => item.Value == intake.AssigneeMode) ?? AssigneeModeOptions[0];
            Assignees = IncludeMissing(project.Issues.Choices.Assignees.Select(item => new WorkspaceChoice(item.Id, item.Login)),
                intake.AssigneeId);
            SelectedAssignee = Assignees.FirstOrDefault(item => item.Id == intake.AssigneeId);
            var labels = project.Issues.Choices.Labels.Select(item => new WorkspaceChoice(item.Id, item.Name)).ToList();
            labels.AddRange(intake.RequiredLabelIds.Where(id => labels.All(item => item.Id != id))
                .Select(id => new WorkspaceChoice(id,
                    Localization.ProjectSettings.MissingLabel(id.ToString(CultureInfo.InvariantCulture)))));
            Labels = labels.Select(item => new WorkspaceLabelOption(item.Id!.Value, item.Title,
                intake.RequiredLabelIds.Contains(item.Id.Value), SaveSettings)).ToArray();
            Milestones = [new(null, Localization.ProjectSettings.AnyMilestone), .. IncludeMissing(
                project.Issues.Choices.Milestones.Select(item => new WorkspaceChoice(item.Id, item.Title)), intake.MilestoneId),];
            SelectedMilestone = Milestones.FirstOrDefault(item => item.Id == intake.MilestoneId);
            GuidanceStatus = project.Guidance is { RevisionAvailable: true, } guidance
                ? $"{guidance.Branch} · {guidance.Revision}"
                : Localization.Setup.NeedsVerificationDetail(
                    project.Guidance?.Revision ?? project.Diagnostic ?? Localization.Setup.TargetRevisionUnavailable);
        }
        finally
        {
            _applying = previous;
        }

        FilterIssues();
    }

    private static List<WorkspaceChoice> IncludeMissing(IEnumerable<WorkspaceChoice> values, long? id)
    {
        var list = values.ToList();
        if (id is not null && list.All(item => item.Id != id))
        {
            list.Add(new(id, Localization.ProjectSettings.UnavailableId(id.Value.ToString(CultureInfo.InvariantCulture))));
        }

        return list;
    }

    private void FilterIssues()
    {
        var id = SelectedIssue?.Issue.Id;
        var openIssues = SelectedProject?.Issues.Issues.Where(item => item.Issue.IsOpen).ToArray() ?? Array.Empty<ObservedIssue>();
        var issues = IssueSearch.Apply(openIssues, ManagedIssues, Search, HeaderConnection?.Connection.LastKnownLogin);
        if (!VisibleIssues.SequenceEqual(issues))
        {
            VisibleIssues = issues;
            var visibleReferences = issues.Select(item => item.Reference).ToHashSet();
            PreparationSelection = PreparationSelection.Where(item => visibleReferences.Contains(item.Reference)).ToArray();
        }

        SelectedIssue = VisibleIssues.FirstOrDefault(item => item.Issue.Id == id)
            ?? (VisibleIssues.Count > 0 ? VisibleIssues[0] : null);
        if (SelectedProject is not { } project)
        {
            return;
        }

        UpdateIssueStatus(project);
    }

    private void UpdateIssueStatus(ProjectObservation project)
    {
        IssueStatus = project.Issues.Diagnostic ?? (project.Issues.State == IssueSyncState.Stale ? Localization.Issues.SyncStale : "");
    }

    private void SaveSettings()
    {
        if (_switching || _applying || SelectedProject is not { } project || ProjectConnection is not { } connection
            || !int.TryParse(Interval, CultureInfo.InvariantCulture, out var interval) || interval <= 0
            || (AssigneeMode == AssigneeMode.SpecificAccount && SelectedAssignee?.Id is null))
        {
            return;
        }

        var registration = project.Registration with
        {
            ConnectionId = connection.Connection.Id,
            ConnectionAccountId = connection.Connection.AccountId,
            TargetBranchOverride = TargetBranch,
            IssueSyncIntervalSeconds = interval,
            Intake = new(AssigneeMode, SelectedAssignee?.Id, Labels.Where(item => item.Selected).Select(item => item.Id).ToArray(),
                SelectedMilestone?.Id),
        };
        _settingsSave = SaveAfterAsync(_settingsSave, registration, _workspaceGeneration);
    }

    private async Task SaveAfterAsync(Task previous, ProjectRegistration registration, long generation)
    {
        await previous.ConfigureAwait(true);
        if (generation != _workspaceGeneration)
        {
            return;
        }

        await RunAsync(() => _workspace.UpdateSettingsAsync(registration, CancellationToken.None)).ConfigureAwait(true);
    }
}