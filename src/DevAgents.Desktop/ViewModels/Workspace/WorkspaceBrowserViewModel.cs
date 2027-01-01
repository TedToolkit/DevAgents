// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

using Avalonia.Collections;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceService _workspace;

    private readonly IReviewWorkflowService? _reviewWorkflow;

    private readonly IRuntimeService? _runtime;

    private readonly ITaskService? _taskService;

    private readonly IManagedIssueService? _managedIssueService;

    private readonly IProjectObjectResolver? _projectObjectResolver;

    private readonly WorkspaceServiceOptions _workspaceOptions;

    private readonly BackgroundOperationScope _backgroundScope = new();

    private readonly AvaloniaList<ObservedIssue> _aggregateIssueRows = [];

    private readonly Dictionary<(string? Root, RepositoryIdentity Identity, Guid StateId), DateTimeOffset> _projectRefreshTimes = [];

    private int _workspaceUpdateQueued;

    private bool _updatingIssueQuery;

    private bool _applying;

    private bool _running;

    private bool _switching;

    private bool _synchronizingNavigation;

    private WorkspaceState? _appliedNavigationState;

    private string? _appliedNavigationCulture;

    private long _issueFilterGeneration;

    private Task _issueFilterWork = Task.CompletedTask;

    private ProjectPageViewModel? _activeProjectPage;

    private long _activeProjectAuthorityVersion;

    private bool _pageChanged;

    private CancellationToken _windowCancellation;

    private long _workspaceGeneration;

    public WorkspaceBrowserViewModel(IWorkspaceService workspace, ITaskService? tasks = null,
        IManagedIssueService? managedIssues = null, IProjectObjectResolver? resolver = null,
        WorkspaceServiceOptions? workspaceOptions = null, IRuntimeService? runtime = null,
        IReviewWorkflowService? reviewWorkflow = null,
        INotificationService? notifications = null,
        IBulkActionService? bulkActions = null)
    {
        _workspace = workspace;
        _bulkActions = bulkActions;
        _runtime = runtime;
        _reviewWorkflow = reviewWorkflow;
        _taskService = tasks;
        _managedIssueService = managedIssues;
        _projectObjectResolver = resolver;
        _workspaceOptions = workspaceOptions ?? new();
        TaskFilter = new(ArchiveFilter.Active, static status => TaskStatusPresentation.Text(status), TaskStatusPresentation.IsArchived,
            static () => Localization.Tasks.AllActive, static () => Localization.Tasks.Archived,
            TaskFilterChanged, showArchiveWithStatus: false);
        ReviewFilter = new(ArchiveFilter.All, ReviewStatusPresentation.Text, ReviewStatusPresentation.IsArchived,
            static () => Localization.Reviews.AllActive, static () => Localization.Reviews.Archived,
            ReviewFilterChanged, showArchiveWithStatus: true);
        Setup = new(_workspace, () => SelectedProject, () => SelectedEntry, () => _workspaceGeneration);
        Setup.PropertyChanged += OnSetupPropertyChanged;
        ScopeSettings = new(
            _workspace,
            _runtime,
            CurrentSettingsScope,
            () => IsAtRoot,
            () => _switching,
            () => _applying,
            () => SelectedProject,
            () => SelectedGroup,
            () => HeaderConnection,
            () => ProjectConnections,
            ChangeProjectConnectionAsync,
            status => Status = status,
            scope =>
            {
                foreach (var node in WorkspaceNodes.Where(node =>
                    scope.WorkspacePath is null || SameWorkspacePath(node.Path, scope.WorkspacePath)))
                {
                    node.NextSynchronizationAt = null;
                }

                RequestCatalogRefresh();
            },
            mode => DefinitionEditor?.UpdateInheritedDeliveryMode(mode),
            () =>
            {
                OnPropertyChanged(nameof(HeaderConnection));
                OnPropertyChanged(nameof(HasConnectionScope));
                OnPropertyChanged(nameof(ProjectConnections));
                OnPropertyChanged(nameof(FilteredProjectConnections));
            },
            () => _windowCancellation,
            notifications);
        ScopeSettings.PropertyChanged += OnScopeSettingsPropertyChanged;
        Workflow = new(() => SelectedTask, () => ViewedTaskDefinition, () => IsTaskDetailOpen);
        Workflow.PropertyChanged += OnForwardedChildPropertyChanged;
        Delivery = new(
            _taskService,
            TimeProvider.System,
            () => RootDirectory,
            () => SelectedProject,
            () => SelectedEntry,
            () => SelectedTask,
            () => LoadTaskDataAsync());
        ReviewsModel = new(() => SelectedProject, () => _activeProjectPage, RefreshAggregateReviewFilter);
        ReviewsModel.PropertyChanged += OnReviewsChildPropertyChanged;
        ReviewDetail = new(reviewWorkflow, status => Status = status);
        IssueAnnotations = new(
            _managedIssueService,
            () => DetailIssue,
            () => IssueDetailSource,
            () => SelectedProject,
            () => _activeProjectPage,
            () => RootDirectory,
            () => _switching,
            SameWorkspacePath,
            IsCurrentProjectPage,
            updated =>
            {
                ManagedIssues = ManagedIssues.Select(item => item.Id == updated.Id ? updated : item).ToArray();
                DetailIssue = DetailIssue?.Id == updated.Id ? updated : DetailIssue;
            },
            () => LoadTaskDataAsync());
        IssueAnnotations.PropertyChanged += OnForwardedChildPropertyChanged;
        IssuesModel = new(
            () => SelectedIssue,
            () => SelectedProject,
            () => ProjectTasks,
            () => PreparationRequests,
            () => ProjectChatContext,
            diagnostic => IssueAnnotationDiagnostic = diagnostic,
            LoadIssueAnnotation);
        IssuesModel.PropertyChanged += OnIssuesChildPropertyChanged;
        if (_taskService is not null)
        {
            PreparationQueue = _taskService.PreparationQueue;
            _taskService.PreparationQueueChanged += OnTaskServicePreparationQueueChanged;
            _taskService.WorkflowChanged += OnTaskServiceWorkflowChanged;
        }

        if (_runtime is not null)
        {
            _runtime.Changed += OnRuntimeChanged;
        }

        if (_reviewWorkflow is not null)
        {
            _reviewWorkflow.WorkflowChanged += OnReviewWorkflowChanged;
        }

        RefreshLocalization();
        NavigationActivated += (_, _) => RecordNavigation();
        RecordNavigation();
    }

    public ProjectSetupViewModel Setup { get; }

    public ScopeSettingsViewModel ScopeSettings { get; }

    public TaskWorkflowViewModel Workflow { get; }

    public TaskDeliveryViewModel Delivery { get; }

    public ReviewDetailViewModel ReviewDetail { get; }

    public ProjectReviewsViewModel ReviewsModel { get; }

    public IssueAnnotationsViewModel IssueAnnotations { get; }

    public ProjectIssuesViewModel IssuesModel { get; }

    public event EventHandler? ContextChanging;

    private void OnForwardedChildPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
    }

    private void OnReviewsChildPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
        if (args.PropertyName == nameof(ReviewDetailSource))
        {
            OnPropertyChanged(nameof(ReviewDetailProject));
            OnPropertyChanged(nameof(ReviewDetailSourceBranchUrl));
            OnPropertyChanged(nameof(ReviewDetailTargetBranchUrl));
            if (IsReviewDetailOpen)
            {
                ReviewDetail.Bind(ReviewDetailProject, ReviewDetailSource, DetailReview, !_openingDirectReview);
            }
        }

        if (args.PropertyName != nameof(IsReviewDetailOpen))
        {
            return;
        }

        if (IsReviewDetailOpen)
        {
            ReviewDetail.Bind(ReviewDetailProject, ReviewDetailSource, DetailReview, !_openingDirectReview);
        }
        else
        {
            ReviewDetail.Reset();
        }

        OnPropertyChanged(nameof(ShowProjectOverview));
    }

    private void OnIssuesChildPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
        if (args.PropertyName == nameof(IsIssueDetailOpen))
        {
            OnPropertyChanged(nameof(ShowProjectOverview));
        }
        else if (args.PropertyName == nameof(DetailIssue))
        {
            OnPropertyChanged(nameof(CanEditIssueAnnotations));
        }
    }

    private void OnSetupPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
    }

    private void OnScopeSettingsPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.IsNullOrEmpty(args.PropertyName))
        {
            return;
        }

        OnPropertyChanged(args.PropertyName);
    }

    private void OnRuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        Dispatcher.UIThread.Post(RefreshAgentAssignmentSnapshots);
    }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_taskService is not null)
        {
            _taskService.PreparationQueueChanged -= OnTaskServicePreparationQueueChanged;
            _taskService.WorkflowChanged -= OnTaskServiceWorkflowChanged;
        }

        if (_runtime is not null)
        {
            _runtime.Changed -= OnRuntimeChanged;
        }

        _workspace.StateChanged -= OnWorkspaceChanged;
        Setup.PropertyChanged -= OnSetupPropertyChanged;
        Setup.Dispose();
        ScopeSettings.PropertyChanged -= OnScopeSettingsPropertyChanged;
        Workflow.PropertyChanged -= OnForwardedChildPropertyChanged;
        Workflow.Dispose();
        ReviewsModel.PropertyChanged -= OnReviewsChildPropertyChanged;
        IssueAnnotations.PropertyChanged -= OnForwardedChildPropertyChanged;
        IssueAnnotations.Dispose();
        IssuesModel.PropertyChanged -= OnIssuesChildPropertyChanged;
        if (_workflowReloadTimer is not null)
        {
            _workflowReloadTimer.Stop();
            _workflowReloadTimer.Tick -= OnWorkflowReloadTimerTick;
        }

        StopWorkflowDurationTimer();
        CancelCatalogRefresh();
        CancelTaskPreload();
        _backgroundScope.Dispose();
    }

    public event EventHandler? NavigationActivated;

    public event EventHandler? ConnectionsRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveDirectory))]
    public partial string? RootDirectory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRecentWorkspaces))]
    [NotifyPropertyChangedFor(nameof(ShowWelcome))]
    [NotifyPropertyChangedFor(nameof(HasScopeTabs))]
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
    [NotifyPropertyChangedFor(nameof(IsViewingWorkspace))]
    [NotifyPropertyChangedFor(nameof(ShowWelcome))]
    [NotifyPropertyChangedFor(nameof(HasScopeTabs))]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingWorkspace))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    public partial bool IsAtRoot { get; set; } = true;

    public bool IsViewingWorkspace
    {
        get
        {
            return IsOpen && !IsAtRoot;
        }
    }

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectReadyForActions))]
    [NotifyPropertyChangedFor(nameof(IsScopeReadyForPrepare))]
    [NotifyPropertyChangedFor(nameof(IsConnectionEditorLoading))]
    [NotifyPropertyChangedFor(nameof(CanChangeScopeSettings))]
    public partial bool IsBusy { get; set; }

    partial void OnIsBusyChanged(bool value)
    {
        NotifyActionAvailabilityChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnlinkedProject))]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectReadyForActions))]
    [NotifyPropertyChangedFor(nameof(IsScopeReadyForPrepare))]
    public partial bool IsDiscovering { get; set; }

    partial void OnIsDiscoveringChanged(bool value)
    {
        NotifyActionAvailabilityChanged();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectLoading))]
    [NotifyPropertyChangedFor(nameof(IsProjectReadyForActions))]
    [NotifyPropertyChangedFor(nameof(IsScopeReadyForPrepare))]
    public partial bool IsInitializing { get; set; }

    partial void OnIsInitializingChanged(bool value)
    {
        NotifyActionAvailabilityChanged();
    }

    public bool IsProjectRefreshing
    {
        get
        {
            return _activeProjectPage?.IsRefreshing == true;
        }
    }

    public string ProjectRefreshTooltip
    {
        get
        {
            var last = SelectedProject?.Issues.FinishedAt;
            if (SelectedProject is { } project && _projectRefreshTimes.TryGetValue((RootDirectory, project.Registration.Identity,
                    project.Registration.ProjectStateId), out var refresh)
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
                || SelectedProject?.Issues.State == IssueSyncState.Pending || (IsInitializing && !HasConnectedProject);
        }
    }

    public bool IsProjectLoading
    {
        get
        {
            if (IsAggregateScope)
            {
                return IsBusy || _switching || IsInitializing;
            }

            return IsBusy || _switching || IsInitializing
                || SelectedProject?.IsStartupPreview == true;
        }
    }

    public bool HasLocalProjectContext
    {
        get
        {
            return RootDirectory is not null && SelectedProject is { Registration: not null, };
        }
    }

    public bool IsScopeReadyForPrepare
    {
        get
        {
            return IsAggregateScope ? !IsProjectLoading : IsProjectReadyForActions;
        }
    }

    private void NotifyActionAvailabilityChanged()
    {
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsProjectLoading));
        OnPropertyChanged(nameof(IsProjectReadyForActions));
        OnPropertyChanged(nameof(IsScopeReadyForPrepare));
        ExecuteBulkActionCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanBrowseScope));
        OnPropertyChanged(nameof(CanChangeScopeSettings));
        OnPropertyChanged(nameof(CanPrepareIssues));
        OnPropertyChanged(nameof(PrepareButtonTooltip));
        OnPropertyChanged(nameof(CanRetryPreparation));
        OnPropertyChanged(nameof(CanEditIssueAnnotations));
        RefreshTaskControlAvailability();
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
    public partial string LinkServerAddress { get; set; } = "https://gitlab.com";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsRemoteChoice))]
    [NotifyPropertyChangedFor(nameof(HasConnectableRemote))]
    [NotifyPropertyChangedFor(nameof(HasUnmanagedRemote))]
    public partial IReadOnlyList<GitRemote> Remotes { get; set; } = [];

    public bool ShowConnectionList
    {
        get
        {
            return HasConnections || !ShowConnectionEditor;
        }
    }

    public ObservableCollection<object> NavigationRoots { get; } = [];

    [ObservableProperty]
    public partial string NavigationSearch { get; set; } = "";

    [ObservableProperty]
    public partial object? SelectedNavigation { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedGroup))]
    [NotifyPropertyChangedFor(nameof(SelectedRepositoryUrl))]
    [NotifyPropertyChangedFor(nameof(ScopeRepositoryIcon))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    public partial WorkspaceProjectGroup? SelectedGroup { get; set; }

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
    [NotifyPropertyChangedFor(nameof(ScopeRepositoryIcon))]
    [NotifyPropertyChangedFor(nameof(UnmanagedRemoteMessage))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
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
    [NotifyPropertyChangedFor(nameof(PrepareButtonTooltip))]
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
            if (IsAtRoot)
            {
                return Localization.Common.AppName;
            }

            return SelectedEntry is { RelativePath: ".", FullName: null, } ? Title
                : SelectedEntry?.Name ?? (HasSelectedGroup ? SelectedGroup!.Name : Title);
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

    public MaterialIconKind ScopeRepositoryIcon
    {
        get
        {
            return SelectedEntry?.Icon ?? SelectedGroup?.Icon ?? MaterialIconKind.SourceRepository;
        }
    }

    public Uri? SelectedRepositoryUrl
    {
        get
        {
            return SelectedEntry is not null ? WorkspaceNavigationBuilder.GetRepositoryUrl(SelectedEntry)
                : WorkspaceNavigationBuilder.GetGroupUrl(SelectedGroup);
        }
    }

    [ObservableProperty]
    public partial bool ShowManagement { get; set; } = true;

    [ObservableProperty]
    public partial string GuidanceStatus { get; set; } = Localization.Setup.NeedsVerification;

    public void RefreshLocalization()
    {
        var previousApplying = _applying;
        _applying = true;
        try
        {
            if (!IsOpen)
            {
                Title = Localization.Workspace.DefaultTitle;
            }

            if (SelectedProject is null)
            {
                IssueStatus = Remotes.Count == 0 ? Localization.Issues.NoProjectSelected : Localization.Workspace.ConnectProviderToSync;
            }
            else
            {
                ApplySettings(SelectedProject);
            }

            OnPropertyChanged(nameof(DefaultDeliveryModeOptions));
            OnPropertyChanged(nameof(OutputLanguageOptions));
            OnPropertyChanged(nameof(PreparationGranularityOptions));
            OnPropertyChanged(nameof(PreparationGranularityChoices));
            OnPropertyChanged(nameof(PreparationQueueSummaryText));
            OnPropertyChanged(nameof(TaskCriterionKindOptions));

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
            TaskFilter.RefreshLocalization();
            ReviewFilter.RefreshLocalization();
            RefreshTaskLocalization();
            RefreshIssueLocalization();
        }
        finally
        {
            _applying = previousApplying;
        }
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
        _backgroundScope.Attach(cancellationToken);
        _running = true;
        _workspace.StateChanged += OnWorkspaceChanged;
        try
        {
            ApplyState();
            var connectionsTask = Task.Run(async () =>
            {
                try
                {
                    await _workspace.LoadConnectionsAsync(cancellationToken).ConfigureAwait(false);
                    return (string?)null;
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    return exception.Message;
                }
            }, cancellationToken);

            await ReadRecentsAsync(cancellationToken, refreshCatalog: true).ConfigureAwait(true);
            if (await connectionsTask.ConfigureAwait(true) is { } connectionError)
            {
                Status = connectionError;
            }
            else
            {
                ApplyState();
            }

            await Task.WhenAll(_workspace.MonitorAsync(cancellationToken), MonitorCatalogAsync(cancellationToken)).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Closing the window also cancels initial connection and directory reads.
        }
        finally
        {
            _workspace.StateChanged -= OnWorkspaceChanged;
            _running = false;
            CancelTaskPreload();
            CancelCatalogRefresh();
            _backgroundScope.Dispose();
            await WaitForPendingRefreshWorkAsync().ConfigureAwait(true);
            await ScopeSettings.SettingsSave.ConfigureAwait(true);
            _ = await FlushIssueAnnotationsAsync().ConfigureAwait(true);
            await _workspace.CloseAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    public async Task OpenFolderAsync(string path, bool selectSingleProject = true)
    {
        if (_switching)
        {
            return;
        }

        var homeNavigationVersion = _homeNavigationVersion;
        _switching = true;
        ScopeSettings.NotifyScopeContextChanged();
        CancelCatalogRefresh();
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await ScopeSettings.SettingsSave.ConfigureAwait(true);
            if (!await FlushIssueAnnotationsAsync().ConfigureAwait(true))
            {
                Status = Localization.Issues.AnnotationSaveFailed;
                return;
            }

            _workspaceGeneration++;
            if (_pendingNavigationItem is null)
            {
                if (homeNavigationVersion == _homeNavigationVersion)
                {
                    IsAtRoot = false;
                }

                ResetNavigation(true);
            }

            Status = "";
            try
            {
                await Task.Run(() => _workspace.OpenAsync(path, _windowCancellation)).ConfigureAwait(true);
                if (homeNavigationVersion == _homeNavigationVersion)
                {
                    IsAtRoot = false;
                }

                await ApplyOpenedWorkspaceAsync().ConfigureAwait(true);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
                or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
            {
                Status = exception.Message;
                if (homeNavigationVersion == _homeNavigationVersion && _workspace.State.Root is null)
                {
                    IsAtRoot = true;
                }
            }

            if (_windowCancellation.IsCancellationRequested)
            {
                return;
            }

            await ReadRecentsAsync(_windowCancellation).ConfigureAwait(true);
            if (homeNavigationVersion != _homeNavigationVersion)
            {
                return;
            }

            var entries = AllEntries.ToArray();
            if (!selectSingleProject && _pendingNavigationItem is null)
            {
                ResetNavigation(false);
            }
            else if (selectSingleProject && entries.Length == 1 && SelectedEntry is null && SelectedGroup is null)
            {
                SelectEntry(entries[0]);
            }
        }
        finally
        {
            _switching = false;
            ScopeSettings.NotifyScopeContextChanged();
            NotifyActionAvailabilityChanged();
            if (selectSingleProject)
            {
                RecordNavigation();
            }

            _backgroundScope.Run(_ => ProcessTreeNavigationAsync());
        }
    }

    internal async Task CloseWorkspaceAsync(CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        _switching = true;
        ScopeSettings.NotifyScopeContextChanged();
        ContextChanging?.Invoke(this, EventArgs.Empty);
        try
        {
            await ScopeSettings.SettingsSave.ConfigureAwait(true);
            if (!await FlushIssueAnnotationsAsync().ConfigureAwait(true))
            {
                Status = Localization.Issues.AnnotationSaveFailed;
                return;
            }

            _workspaceGeneration++;
            await RunAsync(() => _workspace.CloseAsync(cancellationToken)).ConfigureAwait(true);
            IsAtRoot = true;
            ResetNavigation(true);
        }
        finally
        {
            _switching = false;
            ScopeSettings.NotifyScopeContextChanged();
            RecordNavigation();
            _backgroundScope.Run(_ => ProcessTreeNavigationAsync());
        }
    }

    [RelayCommand]
    private async Task ForgetRecentAsync(RecentWorkspace recent, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return;
        }

        if (SameWorkspacePath(RootDirectory, recent.Path))
        {
            await CloseWorkspaceAsync(cancellationToken).ConfigureAwait(true);
            if (SameWorkspacePath(RootDirectory, recent.Path))
            {
                return;
            }
        }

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
        IsAtRoot = false;
        ResetNavigation(false);
        RequestCatalogRefresh();
        NavigationActivated?.Invoke(this, EventArgs.Empty);
    }

    partial void OnRecentSearchChanged(string value)
    {
        FilterRecents();
    }

    private async Task ReadRecentsAsync(CancellationToken cancellationToken, bool refreshCatalog = true)
    {
        try
        {
            RecentWorkspaces = await Task.Run(() => _workspace.ReadRecentWorkspacesAsync(cancellationToken)).ConfigureAwait(true);
            FilterRecents();
            Title = ResolveWorkspaceTitle(RootDirectory);
            RebuildNavigationRoots();
            RefreshAggregateScope();
            if (refreshCatalog)
            {
                RequestCatalogRefresh();
            }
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

    [RelayCommand]
    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (_switching || !SameWorkspacePath(RootDirectory, _workspace.State.Root)
            || SelectedProject is not { IsStartupPreview: false, } project || _activeProjectPage is not { } page)
        {
            return;
        }

        var root = RootDirectory;
        var authority = page.AuthorityVersion;
        var refreshKey = (root, project.Registration.Identity, project.Registration.ProjectStateId);
        bool IsCurrentPage()
        {
            return ReferenceEquals(_activeProjectPage, page) && page.AuthorityVersion == authority
                && SamePresentationScope(root, project.Registration);
        }

        page.IsRefreshing = true;
        OnPropertyChanged(nameof(IsProjectRefreshing));
        NotifyActionAvailabilityChanged();
        try
        {
            await Task.Run(() => _workspace.RefreshAsync(project.Registration.Identity, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            await ApplyOpenedWorkspaceAsync().ConfigureAwait(true);
            if (!IsCurrentPage())
            {
                return;
            }

            await Task.WhenAll(LoadTaskDataAsync(), LoadManagedIssueDataAsync(), LoadReviewDataAsync()).ConfigureAwait(true);
            if (!cancellationToken.IsCancellationRequested && IsCurrentPage())
            {
                _projectRefreshTimes[refreshKey] = DateTimeOffset.UtcNow;
                OnPropertyChanged(nameof(ProjectRefreshTooltip));
                Status = "";
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
        {
            if (IsCurrentPage() && !cancellationToken.IsCancellationRequested)
            {
                Status = exception.Message;
            }
        }
        finally
        {
            if (page.AuthorityVersion == authority)
            {
                page.IsRefreshing = false;
                if (ReferenceEquals(_activeProjectPage, page))
                {
                    OnPropertyChanged(nameof(IsProjectRefreshing));
                    NotifyActionAvailabilityChanged();
                }
            }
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

        _backgroundScope.Run(_ => RequestTreeNavigationAsync(value));
    }

    private void SelectGroupCore(WorkspaceProjectGroup group)
    {
        IsAtRoot = false;
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        if (IsTaskDetailOpen && !_openingDirectTask)
        {
            ResetTaskDetail();
        }

        WithNavigationSync(() =>
        {
            SelectedEntry = null;
            SelectedGroup = group;
            SelectedNavigation = group;
        });
        ShowManagement = true;
        ResetAggregateQuery();
        RefreshAggregateScope();
        RequestCatalogRefresh();
    }

    private void SelectEntryCore(WorkspaceProjectEntry entry)
    {
        if (!IsAtRoot && !ShowManagement && ShowProjectOverview && ReferenceEquals(SelectedEntry, entry))
        {
            return;
        }

        IsAtRoot = false;
        if (IsIssueDetailOpen)
        {
            ResetIssueDetail();
        }

        if (IsTaskDetailOpen && !_openingDirectTask)
        {
            ResetTaskDetail();
        }

        WithNavigationSync(() =>
        {
            SelectedGroup = WorkspaceNavigationBuilder.FindOwnerGroup(Groups, entry);
            SelectedEntry = entry;
            SelectedNavigation = entry;
        });
        RemoteAddress = "";
        RemoteProvider = RepositoryPlatform.GitHub;
        ShowManagement = false;
        RefreshAggregateScope();
        if (SelectedProject is not { IsStartupPreview: false, } project || !HasConnectedProject)
        {
            return;
        }

        _backgroundScope.Run(token => RefreshSelectedIfDueAsync(project.Registration.Identity, token));
    }

    internal Task WaitForPendingRefreshWorkAsync()
    {
        return Task.WhenAll(AllEntries.Select(entry => entry.Content.RefreshWork)
            .Append(_activeProjectPage?.RefreshWork ?? Task.CompletedTask).Append(_catalogRefreshTask).Distinct());
    }

    private Task RefreshSelectedIfDueAsync(RepositoryIdentity identity, in CancellationToken cancellationToken)
    {
        if (_disposed || cancellationToken.IsCancellationRequested || _activeProjectPage is not { } page)
        {
            return Task.CompletedTask;
        }

        if (page.RefreshWork.IsCompleted)
        {
            page.RefreshWork = RefreshProjectIfDueCoreAsync(page, identity, cancellationToken);
        }

        return page.RefreshWork;
    }

    private async Task RefreshProjectIfDueCoreAsync(ProjectPageViewModel page, RepositoryIdentity identity,
        CancellationToken cancellationToken)
    {
        var root = RootDirectory;
        var authorityVersion = page.AuthorityVersion;
        try
        {
            await Task.Run(() => SameWorkspacePath(_workspace.State.Root, root)
                    ? _workspace.RefreshIfDueAsync(identity, cancellationToken) : Task.CompletedTask, cancellationToken)
                .ConfigureAwait(true);
            if (_taskService is not null && !cancellationToken.IsCancellationRequested && SameWorkspacePath(_workspace.State.Root, root))
            {
                try
                {
                    await Task.Run(() => _taskService.RefreshOpenDeliveriesAsync(identity, cancellationToken), cancellationToken)
                        .ConfigureAwait(true);
                    if (!cancellationToken.IsCancellationRequested && ReferenceEquals(_activeProjectPage, page)
                        && page.AuthorityVersion == authorityVersion && SelectedProject?.Registration.Identity == identity)
                    {
                        await LoadTaskDataAsync(reuse: true).ConfigureAwait(true);
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException
                    or UnauthorizedAccessException or HttpRequestException or NotSupportedException)
                {
                    // Best-effort delivery sync; ignore transient/offline errors.
                }
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or OperationCanceledException
            or UnauthorizedAccessException or HttpRequestException)
        {
            if (!cancellationToken.IsCancellationRequested && ReferenceEquals(_activeProjectPage, page)
                && page.AuthorityVersion == authorityVersion && SameWorkspacePath(RootDirectory, root)
                && SelectedProject?.Registration.Identity == identity)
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
        OnPropertyChanged(nameof(DefaultBranchUrl));
    }

    private void RefreshSelectedEntryState(WorkspaceProjectEntry? value, bool preserveRemote)
    {
        var previousRemote = preserveRemote ? SelectedRemote : null;
        var previousProject = SelectedProject;
        var nextProject = value?.Project;
        if (nextProject is not null && (!SameWorkspacePath(RootDirectory, _workspace.State.Root)
                || (_switching && _workspace.State.IsDiscovering)))
        {
            var issues = nextProject.Issues.State == IssueSyncState.Fresh
                ? nextProject.Issues with { State = IssueSyncState.Stale, } : nextProject.Issues;
            nextProject = nextProject with { IsStartupPreview = true, Issues = issues, };
        }

        var page = value?.Content;
        if (!ReferenceEquals(_activeProjectPage, page))
        {
            _activeProjectPage = page;
            _pageChanged = true;
        }

        var authorityVersion = page?.AuthorityVersion ?? 0;
        if (_activeProjectAuthorityVersion != authorityVersion)
        {
            _pageChanged = true;
            _activeProjectAuthorityVersion = authorityVersion;
        }

        SelectedProject = nextProject;
        if (_pageChanged)
        {
            OnSelectedProjectChanged(previousProject, nextProject);
        }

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

        IssueStatus = Remotes.Count == 0 ? "" : Localization.Workspace.ConnectProviderToSync;
    }

    partial void OnSelectedProjectChanged(ProjectObservation? oldValue, ProjectObservation? newValue)
    {
        RefreshPreparationDisplay();
        var value = newValue;
        if (!_applying)
        {
            ApplySettings(value);
        }

        var projectIdentityChanged = oldValue?.Registration.Identity != value?.Registration.Identity
            || oldValue?.Registration.ProjectStateId != value?.Registration.ProjectStateId;
        var scopeChanged = _pageChanged || projectIdentityChanged;
        _pageChanged = false;
        if (scopeChanged || !ReferenceEquals(oldValue?.Issues.AccountAvatars, value?.Issues.AccountAvatars))
        {
            IssuePresentationRevision++;
        }

        if (scopeChanged || !ReferenceEquals(oldValue?.Reviews?.AccountAvatars, value?.Reviews?.AccountAvatars)
            || !ReferenceEquals(oldValue?.Issues.AccountAvatars, value?.Issues.AccountAvatars))
        {
            ReviewPresentationRevision++;
        }

        if (scopeChanged)
        {
            ClearSelection();
            _restoringScopeDiagnostics = true;
            try
            {
                Status = "";
                ObjectReferenceDiagnostic = "";
                _issueFilterGeneration++;
                _reviewFilterGeneration++;
                ProjectConnectionSearch = "";
                SelectedIssue = null;
                _resettingIssueScope = true;
                try
                {
                    SetIssueQuery(_activeProjectPage?.Search ?? AggregateIssueQuery(), true);
                }
                finally
                {
                    _resettingIssueScope = false;
                }

                ResetTaskFilters(TaskFilter.Archive);

                _resettingReviewScope = true;
                try
                {
                    SetReviewQuery(_activeProjectPage?.ReviewSearch ?? AggregateReviewQuery(), true);
                }
                finally
                {
                    _resettingReviewScope = false;
                }

                SelectedObservedReview = null;
                if (!_openingDirectTask && _activeProjectPage?.Tasks.Value is null && (projectIdentityChanged || !IsTaskDetailOpen))
                {
                    ClearTaskData();
                }

                if (_activeProjectPage?.ManagedIssues.Value is null)
                {
                    ClearManagedIssueData();
                }

                if (!_openingDirectReview && _activeProjectPage?.Reviews.Value is null && (projectIdentityChanged || !IsReviewDetailOpen))
                {
                    ClearReviewData();
                }

                PreparationMessage = "";
                TaskActionError = "";
                OpenIssueCount = _activeProjectPage?.OpenIssueCount ?? 0;
                OpenReviewCount = _activeProjectPage?.OpenReviewCount ?? 0;
                PublishCachedProjectContent();
                ReconcileCachedSelection(SelectedProjectTab);
                OnPropertyChanged(nameof(IssueBranches));
                OnPropertyChanged(nameof(VisibleIssues));
                OnPropertyChanged(nameof(VisibleObservedReviews));
                OnPropertyChanged(nameof(VisibleProjectTasks));
                OnPropertyChanged(nameof(VisiblePreparationRequests));
                OnPropertyChanged(nameof(VisibleReviews));
                OnPropertyChanged(nameof(HasVisibleReviews));
                OnPropertyChanged(nameof(IsProjectRefreshing));
                NotifyActionAvailabilityChanged();
            }
            finally
            {
                _restoringScopeDiagnostics = false;
            }

            RefreshScopeDiagnostics();
        }

        EnsureConnectedProjectTab();
        if (oldValue?.Issues.State == IssueSyncState.Disconnected && value is not null && HasConnectedProject)
        {
            if (SelectedProjectTab == ProjectTabIndex.SETTINGS)
            {
                RunWithoutNavigationHistory(() => SelectedProjectTab = ProjectTabIndex.ISSUES);
                ReplaceCurrentNavigation();
            }

            _backgroundScope.Run(token => RefreshSelectedIfDueAsync(value.Registration.Identity, token));
        }

        QueueProjectIssuePresentation(scopeChanged || !ReferenceEquals(oldValue?.Issues.Issues, value?.Issues.Issues)
                || !ReferenceEquals(oldValue?.Issues.Choices, value?.Issues.Choices),
            scopeChanged || !ReferenceEquals(oldValue?.Issues, value?.Issues)
                || oldValue?.Registration.ConnectionId != value?.Registration.ConnectionId);
        QueueProjectReviewPresentation(scopeChanged || !ReferenceEquals(oldValue?.Reviews?.Reviews, value?.Reviews?.Reviews),
            scopeChanged || !ReferenceEquals(oldValue?.Reviews, value?.Reviews)
                || oldValue?.Registration.ConnectionId != value?.Registration.ConnectionId);

        NotifyActionAvailabilityChanged();
        var becameAuthoritative = oldValue?.IsStartupPreview == true && value?.IsStartupPreview == false;
        if (scopeChanged || becameAuthoritative)
        {
            var reuse = !becameAuthoritative && _activeProjectPage?.ContentObservationTime == value?.Issues.FinishedAt;
            if (_activeProjectPage is { } page)
            {
                page.ContentObservationTime = value?.Issues.FinishedAt;
            }

            _backgroundScope.Run(_ => LoadTaskDataAsync(reuse));
            if (value?.IsStartupPreview != true)
            {
                _backgroundScope.Run(_ => LoadManagedIssueDataAsync(reuse));
                _backgroundScope.Run(_ => LoadReviewDataAsync(reuse));
            }
        }
        else if (value?.IsStartupPreview != true && !IsProjectRefreshing
            && ((value?.Issues.FinishedAt is { } finishedAt && oldValue?.Issues.FinishedAt != finishedAt)
            || oldValue?.Registration.ConnectionId != value?.Registration.ConnectionId))
        {
            if (_activeProjectPage is { } page)
            {
                page.ContentObservationTime = value?.Issues.FinishedAt;
            }

            _backgroundScope.Run(_ => LoadTaskDataAsync());
            _backgroundScope.Run(_ => LoadManagedIssueDataAsync());
            _backgroundScope.Run(_ => LoadReviewDataAsync());
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIssueSearch))]
    public partial string IssueQueryText { get; set; } = "";

    partial void OnIssueQueryTextChanged(string value)
    {
        if (_updatingIssueQuery)
        {
            return;
        }

        // Keep the draft under the editor's ownership while its two-way TextBox binding is updating.
        _updatingIssueQuery = true;
        try
        {
            Search = StructuredQueryEngine.Compose(IssueQueryChips, value);
        }
        finally
        {
            _updatingIssueQuery = false;
        }
    }

    partial void OnConnectionsChanged(IReadOnlyList<ConnectionObservation> oldValue, IReadOnlyList<ConnectionObservation> newValue)
    {
        if (ScopeSettings.SettingsSave.IsCompleted && !oldValue.Select(item => (item.Connection.Id, item.Connected))
                .SequenceEqual(newValue.Select(item => (item.Connection.Id, item.Connected))))
        {
            ScopeSettings.InvalidateLoadedScope();
        }

        EnsureConnectedProjectTab();
        InvalidateChangedCatalogAuthority(oldValue, newValue);
        if (IsAggregateScope)
        {
            _aggregateInputs = null;
            if (!_applying)
            {
                RefreshAggregateScope();
            }
        }
        else
        {
            QueueProjectIssuePresentation(false, true);
        }
    }

    partial void OnSelectedProjectTabChanged(int value)
    {
        ClearSelection();
        ReconcileCachedSelection(value);
        if (value != 1 && IsTaskDetailOpen)
        {
            ResetTaskDetail();
        }

        EnsureConnectedProjectTab();
        RecordNavigation();
    }

    private async Task RunAsync(Func<Task> action, string progress = "")
    {
        var diagnosticOwner = CurrentDiagnosticState();
        var entry = SelectedEntry;
        IsBusy = true;
        SetRunStatus(progress, DiagnosticSeverity.Info);
        try
        {
            await action().ConfigureAwait(true);
            SetRunStatus("", DiagnosticSeverity.Info);
            ApplyState();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException or OperationCanceledException or InvalidDataException)
        {
            SetRunStatus(exception.Message, DiagnosticSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }

        void SetRunStatus(string message, DiagnosticSeverity severity)
        {
            if (ReferenceEquals(diagnosticOwner, CurrentDiagnosticState()))
            {
                Status = message;
            }

            if (!diagnosticOwner.SetAction(nameof(Status), message, severity))
            {
                return;
            }

            entry?.RefreshDiagnostics();
            RefreshScopeDiagnostics();
        }
    }

    private void OnWorkspaceChanged(object? sender, EventArgs args)
    {
        if (Interlocked.Exchange(ref _workspaceUpdateQueued, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => _ = ApplyLatestStateAsync(), DispatcherPriority.Background);
    }

    private async Task ApplyLatestStateAsync()
    {
        WorkspaceState? applied = null;
        try
        {
            if (!_running)
            {
                return;
            }

            applied = await TryApplyCurrentNavigationStateAsync(true).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException
            or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Status = exception.Message;
            applied = _workspace.State;
        }
        finally
        {
            Interlocked.Exchange(ref _workspaceUpdateQueued, 0);
            if (_running && !ReferenceEquals(applied, _workspace.State))
            {
                OnWorkspaceChanged(this, EventArgs.Empty);
            }
        }
    }

    private bool NavigationChanged(WorkspaceState state, string culture)
    {
        return _appliedNavigationState is null || _appliedNavigationCulture != culture
            || !SameNavigationInputs(_appliedNavigationState, state);
    }

    private async Task ApplyOpenedWorkspaceAsync()
    {
        while (!_windowCancellation.IsCancellationRequested)
        {
            if (await TryApplyCurrentNavigationStateAsync(false).ConfigureAwait(true) is not null)
            {
                return;
            }
        }
    }

    private async Task<WorkspaceState?> TryApplyCurrentNavigationStateAsync(bool requireRunning)
    {
        var state = _workspace.State;
        if (_pendingNavigationRoot is not null && !SameWorkspacePath(state.Root, _pendingNavigationRoot))
        {
            return state;
        }

        var culture = TedToolkit.Localizations.LocalizationSettings.Culture;
        var groups = NavigationChanged(state, culture)
            ? await Task.Run(() => WorkspaceNavigationBuilder.BuildGroups(state.DiscoveredCheckouts, state.Projects))
                .ConfigureAwait(true)
            : null;
        var latest = _workspace.State;
        if ((requireRunning && !_running) || !SameNavigationInputs(state, latest)
            || culture != TedToolkit.Localizations.LocalizationSettings.Culture)
        {
            return null;
        }

        if (!ReferenceEquals(_appliedNavigationState, latest) || _appliedNavigationCulture != culture)
        {
            ApplyState(latest, groups);
        }

        return latest;
    }

    private static bool SameNavigationInputs(WorkspaceState first, WorkspaceState second)
    {
        return first.IsDiscovering == second.IsDiscovering && SameWorkspacePath(first.Root, second.Root)
            && first.DiscoveredCheckouts.SequenceEqual(second.DiscoveredCheckouts)
            && first.Projects.Select(project => project.Registration)
                .SequenceEqual(second.Projects.Select(project => project.Registration));
    }

    private void ApplyState(WorkspaceState? snapshot = null, IReadOnlyList<WorkspaceProjectGroup>? preparedGroups = null)
    {
        var state = snapshot ?? _workspace.State;
        if (_pendingNavigationRoot is not null && !SameWorkspacePath(state.Root, _pendingNavigationRoot))
        {
            return;
        }

        var culture = TedToolkit.Localizations.LocalizationSettings.Culture;
        var navigationChanged = NavigationChanged(state, culture);
        var rootChanged = !SameWorkspacePath(RootDirectory, state.Root);
        var connectionId = SelectedConnection?.Connection.Id;
        var settingsConnectionId = SettingsConnection?.Connection.Id;
        var pending = SameWorkspacePath(state.Root, _pendingNavigationRoot) ? _pendingNavigationItem : null;
        var selectedPath = (pending as WorkspaceProjectEntry)?.RelativePath ?? SelectedEntry?.RelativePath;
        var selectedGroupKey = (pending as WorkspaceProjectGroup)?.Key ?? (SelectedEntry is null ? SelectedGroup?.Key : null);
        _applying = true;
        _synchronizingNavigation = true;
        try
        {
            RootDirectory = state.Root;
            if (pending is not null)
            {
                IsAtRoot = false;
            }

            IsOpen = state.Root is not null;
            IsDiscovering = state.IsDiscovering;
            IsInitializing = state.IsInitializing;
            Title = ResolveWorkspaceTitle(state.Root);
            var connectionsChanged = !Connections.SequenceEqual(state.Connections);
            if (connectionsChanged)
            {
                Connections = state.Connections;
            }

            var availableConnections = !ShowManagement && HasUnlinkedProject ? LinkConnections : Connections;
            SelectedConnection = availableConnections.FirstOrDefault(item => item.Connection.Id == connectionId)
                ?? (availableConnections.Count == 1 ? availableConnections[0] : null);
            SettingsConnection = Connections.FirstOrDefault(item => item.Connection.Id == settingsConnectionId);
            var rootGroups = navigationChanged ? preparedGroups
                ?? WorkspaceNavigationBuilder.BuildGroups(state.DiscoveredCheckouts, state.Projects)
                : Groups;
            if (!rootChanged && (!navigationChanged || WorkspaceNavigationBuilder.HasSameStructure(Groups, rootGroups)))
            {
                var previousCheckout = SelectedEntry?.Checkout;
                var previousProject = SelectedEntry?.Project;
                if (WorkspaceNavigationBuilder.UpdateObservations(Groups, state.DiscoveredCheckouts, state.Projects, state.IsDiscovering))
                {
                    OnPropertyChanged(nameof(Groups));
                    ActiveWorkspaceNode?.ApplySearch(NavigationSearch);
                }

                OnPropertyChanged(nameof(CanUseActiveContext));
                OnPropertyChanged(nameof(CanRelink));
                if (SelectedEntry is not null && (connectionsChanged || !Equals(previousCheckout, SelectedEntry.Checkout)
                        || !Equals(previousProject, SelectedEntry.Project) || !Equals(SelectedProject, SelectedEntry.Project)))
                {
                    RefreshSelectedEntryState(SelectedEntry, true);
                    ApplySettings(SelectedProject);
                    OnPropertyChanged(nameof(SelectedRepositoryUrl));
                }

                return;
            }

            var previousGroups = rootChanged ? ActiveWorkspaceNode?.Groups ?? [] : Groups;
            if (state.IsDiscovering)
            {
                rootGroups = WorkspaceNavigationBuilder.RetainDiscoveredGroups(previousGroups, rootGroups);
            }

            Groups = WorkspaceNavigationBuilder.MergeGroups(previousGroups, rootGroups);
            WorkspaceNavigationBuilder.UpdateObservations(Groups, state.DiscoveredCheckouts, state.Projects, state.IsDiscovering);
            var allEntries = Groups.SelectMany(group => group.AllProjects).ToArray();
            var nextEntry = selectedPath is not null
                ? allEntries.FirstOrDefault(item => string.Equals(item.RelativePath, selectedPath, StringComparison.Ordinal))
                : null;
            SelectedGroup = ResolveSelectedGroup(Groups, nextEntry, selectedGroupKey);
            SelectedEntry = nextEntry;
            RefreshSelectedEntryState(nextEntry, true);
            RebuildNavigationRootsCore();
            ShowManagement = SelectedEntry is null;
            if (rootChanged && IsAggregateScope && !IsAtRoot)
            {
                ResetAggregateQuery();
            }

            ApplySettings(SelectedProject);
        }
        finally
        {
            _appliedNavigationState = state;
            _appliedNavigationCulture = culture;
            _synchronizingNavigation = false;
            _applying = false;
            RefreshAggregateScope();
            if (!state.IsDiscovering && IsOpen)
            {
                if (navigationChanged)
                {
                    OnPropertyChanged(nameof(OpenProjectRegistrations));
                }

                ScheduleWorkspaceTaskPreload();
                if (ActiveWorkspaceNode is { } activeNode
                    && (activeNode.Preview is null || activeNode.Preview.Projects.Count != state.Projects.Count))
                {
                    RequestCatalogRefresh();
                }
            }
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
            SelectedNavigation = _pendingNavigationItem ?? (IsAtRoot ? null : ActiveWorkspaceNode);
        });
        ShowManagement = true;
        ResetAggregateQuery();
        RefreshAggregateScope();
    }

    private void WithNavigationSync(Action update)
    {
        var previous = _synchronizingNavigation;
        _synchronizingNavigation = true;
        try
        {
            update();
        }
        finally
        {
            _synchronizingNavigation = previous;
        }
    }

    private void RebuildNavigationRootsCore()
    {
        UpdateWorkspaceNodes();
        var active = NavigationRoots.OfType<WorkspaceRootNode>().FirstOrDefault(node => SameWorkspacePath(node.Path, RootDirectory));
        var visibleGroups = active?.Children ?? [];
        if (_pendingNavigationItem is not null && !SameWorkspacePath(RootDirectory, _pendingNavigationRoot))
        {
            SelectedNavigation = _pendingNavigationItem;
            return;
        }

        if (IsAtRoot)
        {
            SelectedNavigation = null;
            return;
        }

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

        SelectedNavigation = active;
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

    private void ApplySettings(ProjectObservation? project)
    {
        if (project is null)
        {
            SyncSetupFromProject(null);
            return;
        }

        var previous = _applying;
        _applying = true;
        try
        {
            var registration = project.Registration;
            GuidanceStatus = project.Guidance is { RevisionAvailable: true, } guidance
                ? $"{guidance.Branch} · {guidance.Revision}"
                : Localization.Setup.NeedsVerificationDetail(
                    project.Guidance?.Revision ?? project.Diagnostic ?? Localization.Setup.TargetRevisionUnavailable);
            SyncSetupFromProject(project);
        }
        finally
        {
            _applying = previous;
        }
    }
}