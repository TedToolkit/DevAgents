// -----------------------------------------------------------------------
// <copyright file="ScopeSettingsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class ScopeSettingsViewModel : ObservableObject
{
    private static readonly TaskDeliveryMode[] _deliveryModeOrder =
    [
        TaskDeliveryMode.DirectCommit,
        TaskDeliveryMode.PullRequest,
        TaskDeliveryMode.PullRequestMerge,
        TaskDeliveryMode.PullRequestSquashMerge,
    ];

    private readonly IWorkspaceService _workspace;

    private readonly IRuntimeService? _runtime;

    private readonly INotificationService? _notifications;

    private readonly Func<WorkspaceSettingsScope> _getCurrentScope;

    private readonly Func<bool> _getIsAtRoot;

    private readonly Func<bool> _getIsSwitching;

    private readonly Func<bool> _getIsApplying;

    private readonly Func<ProjectObservation?> _getSelectedProject;

    private readonly Func<WorkspaceProjectGroup?> _getSelectedGroup;

    private readonly Func<ConnectionObservation?> _getHeaderConnection;

    private readonly Func<IReadOnlyList<ConnectionObservation>> _getProjectConnections;

    private readonly Func<ProjectObservation, ConnectionObservation, CancellationToken, Task<bool>> _changeProjectConnectionAsync;

    private readonly Action<string> _setStatus;

    private readonly Action<WorkspaceSettingsScope> _onScopeSaved;

    private readonly Action<TaskDeliveryMode> _onDefaultDeliveryModeChanged;

    private readonly Action _onConnectionInheritanceChanged;

    private readonly Func<CancellationToken> _getCancellationToken;

    private WorkspaceSettingsScope? _loadedSettingsScope;

    private WorkspaceScopeOverrides _currentOverrides = new();

    private WorkspaceScopeOverrides _effectiveOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
        DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
        OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE,
        DeleteRemoteBranchAfterMerge: WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE,
        DefaultDeliveryDetailLevel: WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL,
        DeliveryArtifactRetentionHours: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS,
        DeliveryReviewCleanupAction: WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION,
        DeliveryArtifactQuotaMegabytes: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES,
        DefaultReviewQuery: WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY);

    private WorkspaceScopeOverrides _parentOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
        DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
        OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE,
        DeleteRemoteBranchAfterMerge: WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE,
        DefaultDeliveryDetailLevel: WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL,
        DeliveryArtifactRetentionHours: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS,
        DeliveryReviewCleanupAction: WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION,
        DeliveryArtifactQuotaMegabytes: WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES,
        DefaultReviewQuery: WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY);

    private bool _applyingScopeSettings;

    private long _scopeSettingsLoadGeneration;

    private long _scopeSettingsSaveGeneration;

    private Task _settingsSave = Task.CompletedTask;

    public ScopeSettingsViewModel(
        IWorkspaceService workspace,
        IRuntimeService? runtime,
        Func<WorkspaceSettingsScope> getCurrentScope,
        Func<bool> getIsAtRoot,
        Func<bool> getIsSwitching,
        Func<bool> getIsApplying,
        Func<ProjectObservation?> getSelectedProject,
        Func<WorkspaceProjectGroup?> getSelectedGroup,
        Func<ConnectionObservation?> getHeaderConnection,
        Func<IReadOnlyList<ConnectionObservation>> getProjectConnections,
        Func<ProjectObservation, ConnectionObservation, CancellationToken, Task<bool>> changeProjectConnectionAsync,
        Action<string> setStatus,
        Action<WorkspaceSettingsScope> onScopeSaved,
        Action<TaskDeliveryMode> onDefaultDeliveryModeChanged,
        Action onConnectionInheritanceChanged,
        Func<CancellationToken> getCancellationToken,
        INotificationService? notifications = null)
    {
        _notifications = notifications;
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(getCurrentScope);
        ArgumentNullException.ThrowIfNull(getIsAtRoot);
        ArgumentNullException.ThrowIfNull(getIsSwitching);
        ArgumentNullException.ThrowIfNull(getIsApplying);
        ArgumentNullException.ThrowIfNull(getSelectedProject);
        ArgumentNullException.ThrowIfNull(getSelectedGroup);
        ArgumentNullException.ThrowIfNull(getHeaderConnection);
        ArgumentNullException.ThrowIfNull(getProjectConnections);
        ArgumentNullException.ThrowIfNull(changeProjectConnectionAsync);
        ArgumentNullException.ThrowIfNull(setStatus);
        ArgumentNullException.ThrowIfNull(onScopeSaved);
        ArgumentNullException.ThrowIfNull(onDefaultDeliveryModeChanged);
        ArgumentNullException.ThrowIfNull(onConnectionInheritanceChanged);
        ArgumentNullException.ThrowIfNull(getCancellationToken);

        _workspace = workspace;
        _runtime = runtime;
        _getCurrentScope = getCurrentScope;
        _getIsAtRoot = getIsAtRoot;
        _getIsSwitching = getIsSwitching;
        _getIsApplying = getIsApplying;
        _getSelectedProject = getSelectedProject;
        _getSelectedGroup = getSelectedGroup;
        _getHeaderConnection = getHeaderConnection;
        _getProjectConnections = getProjectConnections;
        _changeProjectConnectionAsync = changeProjectConnectionAsync;
        _setStatus = setStatus;
        _onScopeSaved = onScopeSaved;
        _onDefaultDeliveryModeChanged = onDefaultDeliveryModeChanged;
        _onConnectionInheritanceChanged = onConnectionInheritanceChanged;
        _getCancellationToken = getCancellationToken;

        ChatAgentRole = new(AgentRole.Chat, SaveAgentAssignments);
        PrepareAgentRole = new(AgentRole.Prepare, SaveAgentAssignments);
        ValidationAgentRole = new(AgentRole.Validation, SaveAgentAssignments);
        DeveloperAgentRole = new(AgentRole.Developer, SaveAgentAssignments);
        ReviewerAgentRole = new(AgentRole.Reviewer, SaveAgentAssignments);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeScopeSettings))]
    public partial bool IsScopeSettingsReady { get; set; }

    public bool CanChangeScopeSettings
    {
        get
        {
            return IsScopeSettingsReady && !_getIsSwitching() && _loadedSettingsScope == _getCurrentScope();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditScopeInterval))]
    public partial bool InheritInterval { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultIssueQuery))]
    public partial bool InheritDefaultIssueQuery { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultReviewQuery))]
    public partial bool InheritDefaultReviewQuery { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultDeliveryMode))]
    public partial bool InheritDefaultDeliveryMode { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditRequireDeliveryApproval))]
    public partial bool InheritRequireDeliveryApproval { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDeleteRemoteBranchAfterMerge))]
    public partial bool InheritDeleteRemoteBranchAfterMerge { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditOutputLanguage))]
    public partial bool InheritOutputLanguage { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultDeliveryDetailLevel))]
    public partial bool InheritDefaultDeliveryDetailLevel { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDeliveryArtifactRetentionHours))]
    public partial bool InheritDeliveryArtifactRetentionHours { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDeliveryReviewCleanupAction))]
    public partial bool InheritDeliveryReviewCleanupAction { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDeliveryArtifactQuotaMegabytes))]
    public partial bool InheritDeliveryArtifactQuotaMegabytes { get; set; } = true;

    [ObservableProperty]
    public partial string Interval { get; set; } =
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultIssueQueryAssignedToMe))]
    public partial string DefaultIssueQuery { get; set; } = WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultReviewQueryReviewerIsMe))]
    public partial string DefaultReviewQuery { get; set; } = WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultDeliveryModeIndex))]
    public partial TaskDeliveryMode DefaultDeliveryMode { get; set; } = WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;

    [ObservableProperty]
    public partial bool RequireDeliveryApproval { get; set; }

    [ObservableProperty]
    public partial bool DeleteRemoteBranchAfterMerge { get; set; } = WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OutputLanguageIndex))]
    public partial AppearanceLanguage OutputLanguage { get; set; } = WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditProjectNotificationOverride))]
    public partial bool InheritProjectNotificationOverride { get; set; } = true;

    [ObservableProperty]
    public partial int ProjectNotificationOverrideIndex { get; set; }

    public bool ShowProjectNotificationOverride
    {
        get
        {
            return _notifications is not null && _getSelectedProject() is not null;
        }
    }

    public bool CanEditProjectNotificationOverride
    {
        get
        {
            return ShowProjectNotificationOverride && !InheritProjectNotificationOverride;
        }
    }

    public static IReadOnlyList<string> ProjectNotificationOverrideOptions
    {
        get
        {
            return
            [
                Localization.Notifications.OverrideActionRequiredOnly,
                Localization.Notifications.OverrideMuted,
            ];
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultDeliveryDetailLevelIndex))]
    public partial DeliveryDetailLevel DefaultDeliveryDetailLevel { get; set; } =
        WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL;

    [ObservableProperty]
    public partial string DeliveryArtifactRetentionHours { get; set; } =
        WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeliveryReviewCleanupActionIndex))]
    public partial DeliveryReviewCleanupAction DeliveryReviewCleanupAction { get; set; } =
        WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION;

    [ObservableProperty]
    public partial string DeliveryArtifactQuotaMegabytes { get; set; } =
        WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES.ToString(CultureInfo.InvariantCulture);

    public AgentRoleAssignmentViewModel ChatAgentRole { get; }

    public AgentRoleAssignmentViewModel PrepareAgentRole { get; }

    public AgentRoleAssignmentViewModel ValidationAgentRole { get; }

    public AgentRoleAssignmentViewModel DeveloperAgentRole { get; }

    public AgentRoleAssignmentViewModel ReviewerAgentRole { get; }

    public bool IsConnectionInherited
    {
        get
        {
            return CanInheritScopeConnection && _currentOverrides.ConnectionId is null
                && (_getSelectedProject() is not { } project || _parentOverrides.ConnectionId is null
                    || (project.Registration.ConnectionId == _parentOverrides.ConnectionId
                        && project.Registration.ConnectionAccountId == _parentOverrides.ConnectionAccountId));
        }
    }

    public bool CanInheritScopeConnection
    {
        get
        {
            var group = _getSelectedGroup();
            return HasConnectionScope && (_getSelectedProject() is not null
                || group?.NamespacePath.Contains('/', StringComparison.Ordinal) == true);
        }
    }

    public bool ShowConnectionPrompt
    {
        get
        {
            return !IsConnectionInherited && _getHeaderConnection() is null;
        }
    }

    public ConnectionObservation? InheritedConnection
    {
        get
        {
            return _getProjectConnections().FirstOrDefault(item => item.Connection.Id == _parentOverrides.ConnectionId
                && item.Connection.AccountId == _parentOverrides.ConnectionAccountId)
                ?? (IsConnectionInherited ? _getHeaderConnection() : null);
        }
    }

    public bool CanInheritScopeSettings
    {
        get
        {
            return !_getIsAtRoot();
        }
    }

    public bool CanEditScopeInterval
    {
        get
        {
            return !InheritInterval || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDefaultIssueQuery
    {
        get
        {
            return !InheritDefaultIssueQuery || !CanInheritScopeSettings;
        }
    }

    public bool DefaultIssueQueryAssignedToMe
    {
        get
        {
            return DefaultIssueQuery.Contains("assignee:@me", StringComparison.OrdinalIgnoreCase);
        }

        set
        {
            var query = value ? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY : "";
            if (DefaultIssueQueryAssignedToMe == value && string.Equals(DefaultIssueQuery, query, StringComparison.Ordinal))
            {
                return;
            }

            DefaultIssueQuery = query;
        }
    }

    public bool CanEditDefaultReviewQuery
    {
        get
        {
            return !InheritDefaultReviewQuery || !CanInheritScopeSettings;
        }
    }

    public bool DefaultReviewQueryReviewerIsMe
    {
        get
        {
            return DefaultReviewQuery.Contains("reviewer:@me", StringComparison.OrdinalIgnoreCase);
        }

        set
        {
            var query = value ? WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY : "";
            if (DefaultReviewQueryReviewerIsMe == value && string.Equals(DefaultReviewQuery, query, StringComparison.Ordinal))
            {
                return;
            }

            DefaultReviewQuery = query;
        }
    }

    public bool CanEditDefaultDeliveryMode
    {
        get
        {
            return !InheritDefaultDeliveryMode || !CanInheritScopeSettings;
        }
    }

    public bool CanEditRequireDeliveryApproval
    {
        get
        {
            return !InheritRequireDeliveryApproval || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDeleteRemoteBranchAfterMerge
    {
        get
        {
            return !InheritDeleteRemoteBranchAfterMerge || !CanInheritScopeSettings;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DefaultDeliveryModeOptions
    {
        get
        {
            return
            [
                Localization.Tasks.DeliveryModeDirectCommit,
                Localization.Tasks.DeliveryModePullRequest,
                Localization.Tasks.DeliveryModePullRequestMerge,
                Localization.Tasks.DeliveryModePullRequestSquashMerge,
            ];
        }
    }

    public int DefaultDeliveryModeIndex
    {
        get
        {
            return IndexOfDeliveryMode(DefaultDeliveryMode);
        }

        set
        {
            if (value < 0 || value >= _deliveryModeOrder.Length)
            {
                return;
            }

            DefaultDeliveryMode = _deliveryModeOrder[value];
        }
    }

    internal static int DefaultDeliveryModeOrderCount
    {
        get
        {
            return _deliveryModeOrder.Length;
        }
    }

    internal static int IndexOfDeliveryMode(TaskDeliveryMode mode)
    {
        var index = Array.IndexOf(_deliveryModeOrder, mode);
        return index >= 0 ? index : 0;
    }

    internal static TaskDeliveryMode DeliveryModeAt(int index)
    {
        return index >= 0 && index < _deliveryModeOrder.Length
            ? _deliveryModeOrder[index]
            : WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
    }

    public bool CanEditOutputLanguage
    {
        get
        {
            return !InheritOutputLanguage || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDefaultDeliveryDetailLevel
    {
        get
        {
            return !InheritDefaultDeliveryDetailLevel || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDeliveryArtifactRetentionHours
    {
        get
        {
            return !InheritDeliveryArtifactRetentionHours || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDeliveryReviewCleanupAction
    {
        get
        {
            return !InheritDeliveryReviewCleanupAction || !CanInheritScopeSettings;
        }
    }

    public bool CanEditDeliveryArtifactQuotaMegabytes
    {
        get
        {
            return !InheritDeliveryArtifactQuotaMegabytes || !CanInheritScopeSettings;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DefaultDeliveryDetailLevelOptions
    {
        get
        {
            return
            [
                Localization.Tasks.DeliverySummaryTab,
                Localization.Tasks.DeliveryDetailsTab,
            ];
        }
    }

    public int DefaultDeliveryDetailLevelIndex
    {
        get
        {
            return (int)DefaultDeliveryDetailLevel;
        }

        set
        {
            if (value is < 0 or > 1)
            {
                return;
            }

            DefaultDeliveryDetailLevel = (DeliveryDetailLevel)value;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> DeliveryReviewCleanupActionOptions
    {
        get
        {
            return
            [
                Localization.ProjectSettings.DeliveryCleanupCleanImmediately,
                Localization.ProjectSettings.DeliveryCleanupCleanAfterDelay,
                Localization.ProjectSettings.DeliveryCleanupMarkOnly,
            ];
        }
    }

    public int DeliveryReviewCleanupActionIndex
    {
        get
        {
            return (int)DeliveryReviewCleanupAction;
        }

        set
        {
            if (value is < 0 or > 2)
            {
                return;
            }

            DeliveryReviewCleanupAction = (DeliveryReviewCleanupAction)value;
        }
    }

    [SuppressMessage("Performance", "CA1822", Justification = "Bound by Avalonia XAML.")]
    public IReadOnlyList<string> OutputLanguageOptions
    {
        get
        {
            return
            [
                Localization.ProjectSettings.FollowInterfaceLanguage,
                Localization.Appearance.LanguageEnglish,
                Localization.Appearance.LanguageSimplifiedChinese,
                Localization.Appearance.LanguageGerman,
                Localization.Appearance.LanguageSpanish,
                Localization.Appearance.LanguageFrench,
                Localization.Appearance.LanguageItalian,
                Localization.Appearance.LanguageJapanese,
                Localization.Appearance.LanguageDutch,
                Localization.Appearance.LanguagePortuguese,
                Localization.Appearance.LanguageRussian,
            ];
        }
    }

    public int OutputLanguageIndex
    {
        get
        {
            return (int)OutputLanguage;
        }

        set
        {
            if (value is < 0 or > 10)
            {
                return;
            }

            OutputLanguage = (AppearanceLanguage)value;
        }
    }

    public bool HasConnectionScope
    {
        get
        {
            return _getSelectedProject() is not null || _getSelectedGroup()?.Provider is not null;
        }
    }

    internal WorkspaceScopeOverrides CurrentOverrides
    {
        get
        {
            return _currentOverrides;
        }
    }

    internal WorkspaceScopeOverrides EffectiveOverrides
    {
        get
        {
            return _effectiveOverrides;
        }
    }

    internal Task SettingsSave
    {
        get
        {
            return _settingsSave;
        }
    }

    internal void InvalidateLoadedScope()
    {
        _loadedSettingsScope = null;
    }

    internal void NotifyScopeContextChanged()
    {
        OnPropertyChanged(nameof(CanChangeScopeSettings));
    }

    internal Task RefreshAsync()
    {
        return LoadAsync(force: true);
    }

    internal async Task LoadAsync(bool force = false)
    {
        var scope = _getCurrentScope();
        if (!force && _loadedSettingsScope == scope)
        {
            return;
        }

        if (_loadedSettingsScope != scope)
        {
            IsScopeSettingsReady = false;
        }

        _loadedSettingsScope = scope;
        var generation = ++_scopeSettingsLoadGeneration;
        var cancellationToken = _getCancellationToken();
        try
        {
            var settings = await Task.Run(() => _workspace.ReadScopeSettingsAsync(scope, cancellationToken)).ConfigureAwait(true);
            if (_getCurrentScope() != scope || generation != _scopeSettingsLoadGeneration)
            {
                return;
            }

            WithApplyingScopeSettings(() =>
            {
                _currentOverrides = settings.Overrides;
                _effectiveOverrides = settings.Effective;
                _parentOverrides = settings.Parent;
                InheritInterval = CanInheritScopeSettings && settings.Overrides.IssueSyncIntervalSeconds is null;
                Interval = (settings.Effective.IssueSyncIntervalSeconds ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS)
                    .ToString(CultureInfo.InvariantCulture);
                InheritDefaultIssueQuery = CanInheritScopeSettings && settings.Overrides.DefaultIssueQuery is null;
                DefaultIssueQuery = settings.Effective.DefaultIssueQuery ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;
                InheritDefaultReviewQuery = CanInheritScopeSettings && settings.Overrides.DefaultReviewQuery is null;
                DefaultReviewQuery = settings.Effective.DefaultReviewQuery ?? WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY;
                InheritDefaultDeliveryMode = CanInheritScopeSettings && settings.Overrides.DefaultDeliveryMode is null;
                DefaultDeliveryMode = settings.Effective.DefaultDeliveryMode ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
                InheritRequireDeliveryApproval = CanInheritScopeSettings && settings.Overrides.RequireDeliveryApproval is null;
                RequireDeliveryApproval = settings.Effective.RequireDeliveryApproval
                    ?? false;
                InheritDeleteRemoteBranchAfterMerge = CanInheritScopeSettings && settings.Overrides.DeleteRemoteBranchAfterMerge is null;
                DeleteRemoteBranchAfterMerge = settings.Effective.DeleteRemoteBranchAfterMerge
                    ?? WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE;
                InheritOutputLanguage = CanInheritScopeSettings && settings.Overrides.OutputLanguage is null;
                OutputLanguage = settings.Effective.OutputLanguage ?? WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE;
                RefreshProjectNotificationOverride();
                InheritDefaultDeliveryDetailLevel = CanInheritScopeSettings && settings.Overrides.DefaultDeliveryDetailLevel is null;
                DefaultDeliveryDetailLevel = settings.Effective.DefaultDeliveryDetailLevel
                    ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL;
                InheritDeliveryArtifactRetentionHours = CanInheritScopeSettings
                    && settings.Overrides.DeliveryArtifactRetentionHours is null;
                DeliveryArtifactRetentionHours = (settings.Effective.DeliveryArtifactRetentionHours
                    ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS)
                    .ToString(CultureInfo.InvariantCulture);
                InheritDeliveryReviewCleanupAction = CanInheritScopeSettings
                    && settings.Overrides.DeliveryReviewCleanupAction is null;
                DeliveryReviewCleanupAction = settings.Effective.DeliveryReviewCleanupAction
                    ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION;
                InheritDeliveryArtifactQuotaMegabytes = CanInheritScopeSettings
                    && settings.Overrides.DeliveryArtifactQuotaMegabytes is null;
                DeliveryArtifactQuotaMegabytes = (settings.Effective.DeliveryArtifactQuotaMegabytes
                    ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES)
                    .ToString(CultureInfo.InvariantCulture);
            });

            RefreshAgentAssignmentEditors(settings);
            _onConnectionInheritanceChanged();
            OnPropertyChanged(nameof(ShowProjectNotificationOverride));
            OnPropertyChanged(nameof(CanEditProjectNotificationOverride));
            OnPropertyChanged(nameof(ProjectNotificationOverrideOptions));
            OnPropertyChanged(nameof(CanInheritScopeSettings));
            OnPropertyChanged(nameof(CanInheritScopeConnection));
            OnPropertyChanged(nameof(CanEditScopeInterval));
            OnPropertyChanged(nameof(CanEditDefaultIssueQuery));
            OnPropertyChanged(nameof(CanEditDefaultReviewQuery));
            OnPropertyChanged(nameof(CanEditDefaultDeliveryMode));
            OnPropertyChanged(nameof(CanEditRequireDeliveryApproval));
            OnPropertyChanged(nameof(CanEditDeleteRemoteBranchAfterMerge));
            OnPropertyChanged(nameof(CanEditOutputLanguage));
            OnPropertyChanged(nameof(CanEditDefaultDeliveryDetailLevel));
            OnPropertyChanged(nameof(CanEditDeliveryArtifactRetentionHours));
            OnPropertyChanged(nameof(CanEditDeliveryReviewCleanupAction));
            OnPropertyChanged(nameof(CanEditDeliveryArtifactQuotaMegabytes));
            OnPropertyChanged(nameof(IsConnectionInherited));
            OnPropertyChanged(nameof(InheritedConnection));
            OnPropertyChanged(nameof(ShowConnectionPrompt));
            IsScopeSettingsReady = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or OperationCanceledException)
        {
            if (_getCurrentScope() == scope && generation == _scopeSettingsLoadGeneration
                && !cancellationToken.IsCancellationRequested)
            {
                _setStatus(exception.Message);
                _loadedSettingsScope = null;
                IsScopeSettingsReady = false;
            }
        }
    }

    internal void RefreshAgentAssignmentSnapshots()
    {
        var snapshots = _runtime?.State.AllRuntimes ?? [];
        var allowCreditsOverage = _runtime?.State.Preference.AllowCreditsOverage ?? false;
        var canInherit = CanInheritScopeSettings;
        var enabled = CanChangeScopeSettings;
        LoadAgentRoleEditors(snapshots, _currentOverrides, _parentOverrides, canInherit, enabled, allowCreditsOverage);
    }

    internal void QueueScopeSettings(WorkspaceScopeOverrides overrides)
    {
        QueueScopeSettings(_getCurrentScope(), overrides);
    }

    internal void QueueScopeSettings(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides)
    {
        if (_getCurrentScope() == scope)
        {
            _scopeSettingsLoadGeneration++;
            _currentOverrides = overrides;
            OnPropertyChanged(nameof(IsConnectionInherited));
            OnPropertyChanged(nameof(InheritedConnection));
            OnPropertyChanged(nameof(ShowConnectionPrompt));
        }

        _settingsSave = SaveScopeSettingsAfterAsync(_settingsSave, scope, overrides, ++_scopeSettingsSaveGeneration);
    }

    internal bool MatchesGroupConnection(ConnectionObservation connection)
    {
        if (_getSelectedGroup() is not { Provider: { } provider, } group || connection.Connection.Provider != provider)
        {
            return false;
        }

        var server = RepositoryIdentity.ServerLabel(provider, connection.Connection.ApiBaseUri);
        return string.Equals(server, group.Server, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnInheritIntervalChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveInterval = (value ? _parentOverrides.IssueSyncIntervalSeconds : _effectiveOverrides.IssueSyncIntervalSeconds)
            ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { IssueSyncIntervalSeconds = effectiveInterval, };
            Interval = effectiveInterval.ToString(CultureInfo.InvariantCulture);
        });

        QueueScopeSettings(_currentOverrides with
        {
            IssueSyncIntervalSeconds = value ? null : effectiveInterval,
        });
    }

    partial void OnIntervalChanged(string value)
    {
        SaveInterval();
    }

    partial void OnInheritDefaultIssueQueryChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveQuery = (value ? _parentOverrides.DefaultIssueQuery : _effectiveOverrides.DefaultIssueQuery)
            ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DefaultIssueQuery = effectiveQuery, };
            DefaultIssueQuery = effectiveQuery;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DefaultIssueQuery = value ? null : effectiveQuery,
        });
    }

    partial void OnDefaultIssueQueryChanged(string value)
    {
        SaveDefaultIssueQuery(value);
    }

    partial void OnInheritDefaultReviewQueryChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveQuery = (value ? _parentOverrides.DefaultReviewQuery : _effectiveOverrides.DefaultReviewQuery)
            ?? WorkspaceScopeOverrides.DEFAULT_REVIEW_QUERY;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DefaultReviewQuery = effectiveQuery, };
            DefaultReviewQuery = effectiveQuery;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DefaultReviewQuery = value ? null : effectiveQuery,
        });
    }

    partial void OnDefaultReviewQueryChanged(string value)
    {
        SaveDefaultReviewQuery(value);
    }

    partial void OnInheritDefaultDeliveryModeChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveMode = (value ? _parentOverrides.DefaultDeliveryMode : _effectiveOverrides.DefaultDeliveryMode)
            ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DefaultDeliveryMode = effectiveMode, };
            DefaultDeliveryMode = effectiveMode;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DefaultDeliveryMode = value ? null : effectiveMode,
        });
    }

    partial void OnDefaultDeliveryModeChanged(TaskDeliveryMode value)
    {
        _onDefaultDeliveryModeChanged(value);
        SaveDefaultDeliveryMode(value);
    }

    partial void OnInheritRequireDeliveryApprovalChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var required = (value ? _parentOverrides.RequireDeliveryApproval : _effectiveOverrides.RequireDeliveryApproval)
            ?? false;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { RequireDeliveryApproval = required, };
            RequireDeliveryApproval = required;
        });

        QueueScopeSettings(_currentOverrides with
        {
            RequireDeliveryApproval = value ? null : required,
        });
    }

    partial void OnRequireDeliveryApprovalChanged(bool value)
    {
        SaveRequireDeliveryApproval(value);
    }

    partial void OnInheritDeleteRemoteBranchAfterMergeChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveDelete = (value ? _parentOverrides.DeleteRemoteBranchAfterMerge : _effectiveOverrides.DeleteRemoteBranchAfterMerge)
            ?? WorkspaceScopeOverrides.DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DeleteRemoteBranchAfterMerge = effectiveDelete, };
            DeleteRemoteBranchAfterMerge = effectiveDelete;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DeleteRemoteBranchAfterMerge = value ? null : effectiveDelete,
        });
    }

    partial void OnDeleteRemoteBranchAfterMergeChanged(bool value)
    {
        SaveDeleteRemoteBranchAfterMerge(value);
    }

    partial void OnInheritOutputLanguageChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveLanguage = (value ? _parentOverrides.OutputLanguage : _effectiveOverrides.OutputLanguage)
            ?? WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { OutputLanguage = effectiveLanguage, };
            OutputLanguage = effectiveLanguage;
        });

        QueueScopeSettings(_currentOverrides with
        {
            OutputLanguage = value ? null : effectiveLanguage,
        });
    }

    partial void OnOutputLanguageChanged(AppearanceLanguage value)
    {
        SaveOutputLanguage(value);
    }

    [RelayCommand]
    private async Task InheritScopeConnectionAsync(CancellationToken cancellationToken)
    {
        if (!CanInheritScopeConnection || _getIsSwitching() || IsConnectionInherited || !CanChangeScopeSettings)
        {
            return;
        }

        var scope = _getCurrentScope();
        await _settingsSave.ConfigureAwait(true);
        if (_getCurrentScope() != scope)
        {
            return;
        }

        var overrides = _currentOverrides with { ConnectionId = null, ConnectionAccountId = null, };
        if (_getSelectedProject() is { } project && InheritedConnection is { } parent
            && (project.Registration.ConnectionId != parent.Connection.Id
                || project.Registration.ConnectionAccountId != parent.Connection.AccountId)
            && (!parent.Connected || !await _changeProjectConnectionAsync(project, parent, cancellationToken).ConfigureAwait(true)))
        {
            return;
        }

        QueueScopeSettings(scope, overrides);
        await _settingsSave.ConfigureAwait(true);
    }

    private void SaveInterval()
    {
        if (_getIsSwitching() || _getIsApplying() || _applyingScopeSettings || !CanEditScopeInterval || !CanChangeScopeSettings
            || !int.TryParse(Interval, CultureInfo.InvariantCulture, out var interval) || interval <= 0)
        {
            return;
        }

        QueueScopeSettings(_currentOverrides with { IssueSyncIntervalSeconds = interval, });
    }

    private void SaveDefaultIssueQuery(string query)
    {
        if (!CanMutateScopeSetting(CanEditDefaultIssueQuery))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultIssueQuery = query, };
        QueueScopeSettings(_currentOverrides with { DefaultIssueQuery = query, });
    }

    private void SaveDefaultReviewQuery(string query)
    {
        if (!CanMutateScopeSetting(CanEditDefaultReviewQuery))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultReviewQuery = query, };
        QueueScopeSettings(_currentOverrides with { DefaultReviewQuery = query, });
    }

    private void SaveDefaultDeliveryMode(TaskDeliveryMode mode)
    {
        if (!CanMutateScopeSetting(CanEditDefaultDeliveryMode))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultDeliveryMode = mode, };
        QueueScopeSettings(_currentOverrides with { DefaultDeliveryMode = mode, });
    }

    private void SaveRequireDeliveryApproval(bool required)
    {
        if (!CanMutateScopeSetting(CanEditRequireDeliveryApproval))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { RequireDeliveryApproval = required, };
        QueueScopeSettings(_currentOverrides with { RequireDeliveryApproval = required, });
    }

    private void SaveDeleteRemoteBranchAfterMerge(bool deleteRemoteBranch)
    {
        if (!CanMutateScopeSetting(CanEditDeleteRemoteBranchAfterMerge))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DeleteRemoteBranchAfterMerge = deleteRemoteBranch, };
        QueueScopeSettings(_currentOverrides with { DeleteRemoteBranchAfterMerge = deleteRemoteBranch, });
    }

    private void SaveOutputLanguage(AppearanceLanguage language)
    {
        if (!CanMutateScopeSetting(CanEditOutputLanguage))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { OutputLanguage = language, };
        QueueScopeSettings(_currentOverrides with { OutputLanguage = language, });
    }

    partial void OnInheritDefaultDeliveryDetailLevelChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveValue = (value ? _parentOverrides.DefaultDeliveryDetailLevel : _effectiveOverrides.DefaultDeliveryDetailLevel)
            ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_DETAIL_LEVEL;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DefaultDeliveryDetailLevel = effectiveValue, };
            DefaultDeliveryDetailLevel = effectiveValue;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DefaultDeliveryDetailLevel = value ? null : effectiveValue,
        });
    }

    partial void OnDefaultDeliveryDetailLevelChanged(DeliveryDetailLevel value)
    {
        if (!CanMutateScopeSetting(CanEditDefaultDeliveryDetailLevel))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultDeliveryDetailLevel = value, };
        QueueScopeSettings(_currentOverrides with { DefaultDeliveryDetailLevel = value, });
    }

    partial void OnInheritDeliveryArtifactRetentionHoursChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveValue = (value
            ? _parentOverrides.DeliveryArtifactRetentionHours
            : _effectiveOverrides.DeliveryArtifactRetentionHours)
            ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DeliveryArtifactRetentionHours = effectiveValue, };
            DeliveryArtifactRetentionHours = effectiveValue.ToString(CultureInfo.InvariantCulture);
        });

        QueueScopeSettings(_currentOverrides with
        {
            DeliveryArtifactRetentionHours = value ? null : effectiveValue,
        });
    }

    partial void OnDeliveryArtifactRetentionHoursChanged(string value)
    {
        if (!CanMutateScopeSetting(CanEditDeliveryArtifactRetentionHours)
            || !int.TryParse(value, CultureInfo.InvariantCulture, out var hours)
            || hours < 0)
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DeliveryArtifactRetentionHours = hours, };
        QueueScopeSettings(_currentOverrides with { DeliveryArtifactRetentionHours = hours, });
    }

    partial void OnInheritDeliveryReviewCleanupActionChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveValue = (value
            ? _parentOverrides.DeliveryReviewCleanupAction
            : _effectiveOverrides.DeliveryReviewCleanupAction)
            ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DeliveryReviewCleanupAction = effectiveValue, };
            DeliveryReviewCleanupAction = effectiveValue;
        });

        QueueScopeSettings(_currentOverrides with
        {
            DeliveryReviewCleanupAction = value ? null : effectiveValue,
        });
    }

    partial void OnDeliveryReviewCleanupActionChanged(DeliveryReviewCleanupAction value)
    {
        if (!CanMutateScopeSetting(CanEditDeliveryReviewCleanupAction))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DeliveryReviewCleanupAction = value, };
        QueueScopeSettings(_currentOverrides with { DeliveryReviewCleanupAction = value, });
    }

    partial void OnInheritDeliveryArtifactQuotaMegabytesChanged(bool value)
    {
        if (!CanMutateScopeSetting(CanInheritScopeSettings))
        {
            return;
        }

        var effectiveValue = (value
            ? _parentOverrides.DeliveryArtifactQuotaMegabytes
            : _effectiveOverrides.DeliveryArtifactQuotaMegabytes)
            ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES;
        WithApplyingScopeSettings(() =>
        {
            _effectiveOverrides = _effectiveOverrides with { DeliveryArtifactQuotaMegabytes = effectiveValue, };
            DeliveryArtifactQuotaMegabytes = effectiveValue.ToString(CultureInfo.InvariantCulture);
        });

        QueueScopeSettings(_currentOverrides with
        {
            DeliveryArtifactQuotaMegabytes = value ? null : effectiveValue,
        });
    }

    partial void OnDeliveryArtifactQuotaMegabytesChanged(string value)
    {
        if (!CanMutateScopeSetting(CanEditDeliveryArtifactQuotaMegabytes)
            || !int.TryParse(value, CultureInfo.InvariantCulture, out var mb)
            || mb < 0)
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DeliveryArtifactQuotaMegabytes = mb, };
        QueueScopeSettings(_currentOverrides with { DeliveryArtifactQuotaMegabytes = mb, });
    }

    private void RefreshAgentAssignmentEditors(WorkspaceScopeSettings settings)
    {
        var snapshots = _runtime?.State.AllRuntimes ?? [];
        var allowCreditsOverage = _runtime?.State.Preference.AllowCreditsOverage ?? false;
        var canInherit = CanInheritScopeSettings;
        var enabled = !_getIsSwitching();
        LoadAgentRoleEditors(snapshots, settings.Overrides, settings.Parent, canInherit, enabled, allowCreditsOverage);
    }

    private void LoadAgentRoleEditors(
        IReadOnlyList<RuntimeSnapshot> snapshots,
        WorkspaceScopeOverrides currentOverrides,
        WorkspaceScopeOverrides parentOverrides,
        bool canInherit,
        bool enabled,
        bool allowCreditsOverage)
    {
        foreach (var editor in AgentRoleEditors())
        {
            editor.Load(snapshots,
                FindRoleAssignment(currentOverrides.AgentAssignments, editor.Role),
                FindRoleAssignment(parentOverrides.AgentAssignments, editor.Role),
                canInherit, enabled, allowCreditsOverage, _runtime);
        }
    }

    private void SaveAgentAssignments()
    {
        if (!CanMutateScopeSetting())
        {
            return;
        }

        var managedRoles = new HashSet<AgentRole>()
        {
            AgentRole.Chat,
            AgentRole.Prepare,
            AgentRole.Validation,
            AgentRole.Developer,
            AgentRole.Reviewer,
        };
        var updated = new List<AgentRoleAssignment>();
        if (_currentOverrides.AgentAssignments is { Count: > 0, } existing)
        {
            updated.AddRange(existing.Where(item => !managedRoles.Contains(item.Role)));
        }

        foreach (var editor in AgentRoleEditors())
        {
            if (editor.OverrideForSave is { } roleOverride)
            {
                updated.Add(roleOverride);
            }
        }

        var normalized = updated.Count > 0 ? updated.OrderBy(item => item.Role).ToArray() : null;
        QueueScopeSettings(_currentOverrides with { AgentAssignments = normalized, });
    }

    private AgentRoleAssignmentViewModel[] AgentRoleEditors()
    {
        return [ChatAgentRole, PrepareAgentRole, ValidationAgentRole, DeveloperAgentRole, ReviewerAgentRole,];
    }

    private static AgentRoleAssignment? FindRoleAssignment(IReadOnlyList<AgentRoleAssignment>? assignments, AgentRole role)
    {
        return assignments?.FirstOrDefault(item => item.Role == role);
    }

    private bool CanMutateScopeSetting(bool canEdit = true)
    {
        return !_applyingScopeSettings && !_getIsApplying() && !_getIsSwitching() && CanChangeScopeSettings && canEdit;
    }

    private void WithApplyingScopeSettings(Action apply)
    {
        _applyingScopeSettings = true;
        try
        {
            apply();
        }
        finally
        {
            _applyingScopeSettings = false;
        }
    }

    private async Task SaveScopeSettingsAfterAsync(Task previous, WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        long generation)
    {
        await previous.ConfigureAwait(true);
        var cancellationToken = _getCancellationToken();
        try
        {
            await Task.Run(() => _workspace.UpdateScopeSettingsAsync(scope, overrides, cancellationToken)).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or OperationCanceledException)
        {
            if (_getCurrentScope() == scope && generation == _scopeSettingsSaveGeneration
                && !cancellationToken.IsCancellationRequested)
            {
                _setStatus(exception.Message);
            }

            return;
        }

        _onScopeSaved(scope);
        if (_getCurrentScope() != scope || generation != _scopeSettingsSaveGeneration)
        {
            return;
        }

        await LoadAsync(true).ConfigureAwait(true);
    }

    partial void OnInheritProjectNotificationOverrideChanged(bool value)
    {
        if (!CanMutateScopeSetting() || _notifications is null || _getSelectedProject() is not { } project)
        {
            return;
        }

        var mode = value
            ? NotificationProjectOverrideMode.Inherit
            : ProjectNotificationOverrideIndex == 1
                ? NotificationProjectOverrideMode.Muted
                : NotificationProjectOverrideMode.ActionRequiredOnly;
        _ = _notifications.SetProjectOverrideAsync(project.Registration.ProjectStateId, mode, _getCancellationToken());
    }

    partial void OnProjectNotificationOverrideIndexChanged(int value)
    {
        if (!CanMutateScopeSetting() || InheritProjectNotificationOverride
            || _notifications is null || _getSelectedProject() is not { } project)
        {
            return;
        }

        var mode = value == 1
            ? NotificationProjectOverrideMode.Muted
            : NotificationProjectOverrideMode.ActionRequiredOnly;
        _ = _notifications.SetProjectOverrideAsync(project.Registration.ProjectStateId, mode, _getCancellationToken());
    }

    private void RefreshProjectNotificationOverride()
    {
        if (_notifications is null || _getSelectedProject() is not { } project)
        {
            InheritProjectNotificationOverride = true;
            ProjectNotificationOverrideIndex = 0;
            return;
        }

        var overrides = _notifications.State.Settings.ProjectOverrides;
        var mode = overrides is not null
            && overrides.TryGetValue(project.Registration.ProjectStateId, out var configured)
            ? configured
            : NotificationProjectOverrideMode.Inherit;
        InheritProjectNotificationOverride = mode == NotificationProjectOverrideMode.Inherit;
        ProjectNotificationOverrideIndex = mode == NotificationProjectOverrideMode.Muted ? 1 : 0;
    }
}