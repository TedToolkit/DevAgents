// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.ScopeSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private WorkspaceSettingsScope? _loadedSettingsScope;

    private WorkspaceScopeOverrides _currentOverrides = new();

    private WorkspaceScopeOverrides _effectiveOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
        DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
        OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE);

    private WorkspaceScopeOverrides _parentOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY,
        DefaultDeliveryMode: WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE,
        OutputLanguage: WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE);

    private bool _applyingScopeSettings;

    private long _scopeSettingsLoadGeneration;

    private long _scopeSettingsSaveGeneration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeScopeSettings))]
    public partial bool IsScopeSettingsReady { get; set; }

    public bool CanChangeScopeSettings
    {
        get
        {
            return IsScopeSettingsReady && !IsProjectLoading && _loadedSettingsScope == CurrentSettingsScope();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditScopeInterval))]
    public partial bool InheritInterval { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultIssueQuery))]
    public partial bool InheritDefaultIssueQuery { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultDeliveryMode))]
    public partial bool InheritDefaultDeliveryMode { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditOutputLanguage))]
    public partial bool InheritOutputLanguage { get; set; } = true;

    private static readonly TaskDeliveryMode[] _deliveryModeOrder =
    [
        TaskDeliveryMode.DirectCommit,
        TaskDeliveryMode.PullRequest,
        TaskDeliveryMode.PullRequestMerge,
        TaskDeliveryMode.PullRequestSquashMerge,
    ];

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
                && (SelectedProject is not { } project || _parentOverrides.ConnectionId is null
                    || (project.Registration.ConnectionId == _parentOverrides.ConnectionId
                        && project.Registration.ConnectionAccountId == _parentOverrides.ConnectionAccountId));
        }
    }

    public bool CanInheritScopeConnection
    {
        get
        {
            return HasConnectionScope && (HasProject || SelectedGroup?.NamespacePath.Contains('/', StringComparison.Ordinal) == true);
        }
    }

    public bool ShowConnectionPrompt
    {
        get
        {
            return !IsConnectionInherited && HeaderConnection is null;
        }
    }

    public ConnectionObservation? InheritedConnection
    {
        get
        {
            return ProjectConnections.FirstOrDefault(item => item.Connection.Id == _parentOverrides.ConnectionId
                && item.Connection.AccountId == _parentOverrides.ConnectionAccountId) ?? (IsConnectionInherited ? HeaderConnection : null);
        }
    }

    public bool CanInheritScopeSettings
    {
        get
        {
            return !IsAtRoot;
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

    public bool CanEditDefaultDeliveryMode
    {
        get
        {
            return !InheritDefaultDeliveryMode || !CanInheritScopeSettings;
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
            return HasProject || (HasSelectedGroup && SelectedGroup?.Provider is not null);
        }
    }

    private WorkspaceSettingsScope CurrentSettingsScope()
    {
        if (IsAtRoot)
        {
            return new(null);
        }

        var group = SelectedGroup;
        return new(RootDirectory, group?.Provider, group?.Server,
            group is { IsLocal: true, } ? "local" : group?.NamespacePath, SelectedProject?.Registration.ProjectStateId,
            SelectedProject?.Registration.Identity);
    }

    internal IWorkspaceService WorkspaceService
    {
        get
        {
            return _workspace;
        }
    }

    internal Task RefreshScopeSettingsAsync()
    {
        return LoadScopeSettingsAsync(force: true);
    }

    private async Task LoadScopeSettingsAsync(bool force = false)
    {
        var scope = CurrentSettingsScope();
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
        try
        {
            var settings = await Task.Run(() => _workspace.ReadScopeSettingsAsync(scope, _windowCancellation)).ConfigureAwait(true);
            if (CurrentSettingsScope() != scope || generation != _scopeSettingsLoadGeneration)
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
                InheritDefaultDeliveryMode = CanInheritScopeSettings && settings.Overrides.DefaultDeliveryMode is null;
                DefaultDeliveryMode = settings.Effective.DefaultDeliveryMode ?? WorkspaceScopeOverrides.DEFAULT_DELIVERY_MODE;
                InheritOutputLanguage = CanInheritScopeSettings && settings.Overrides.OutputLanguage is null;
                OutputLanguage = settings.Effective.OutputLanguage ?? WorkspaceScopeOverrides.DEFAULT_OUTPUT_LANGUAGE;
            });

            RefreshAgentAssignmentEditors(settings);
            OnPropertyChanged(nameof(HeaderConnection));
            OnPropertyChanged(nameof(HasConnectionScope));
            OnPropertyChanged(nameof(ProjectConnections));
            OnPropertyChanged(nameof(FilteredProjectConnections));
            OnPropertyChanged(nameof(CanInheritScopeSettings));
            OnPropertyChanged(nameof(CanInheritScopeConnection));
            OnPropertyChanged(nameof(CanEditScopeInterval));
            OnPropertyChanged(nameof(CanEditDefaultIssueQuery));
            OnPropertyChanged(nameof(CanEditDefaultDeliveryMode));
            OnPropertyChanged(nameof(CanEditOutputLanguage));
            OnPropertyChanged(nameof(IsConnectionInherited));
            OnPropertyChanged(nameof(InheritedConnection));
            OnPropertyChanged(nameof(ShowConnectionPrompt));
            IsScopeSettingsReady = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or OperationCanceledException)
        {
            if (CurrentSettingsScope() == scope && generation == _scopeSettingsLoadGeneration
                && !_windowCancellation.IsCancellationRequested)
            {
                Status = exception.Message;
                _loadedSettingsScope = null;
                IsScopeSettingsReady = false;
            }
        }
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

    private void SaveDefaultIssueQuery(string query)
    {
        if (!CanMutateScopeSetting(CanEditDefaultIssueQuery))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultIssueQuery = query, };
        QueueScopeSettings(_currentOverrides with { DefaultIssueQuery = query, });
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

    private void SaveDefaultDeliveryMode(TaskDeliveryMode mode)
    {
        if (!CanMutateScopeSetting(CanEditDefaultDeliveryMode))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultDeliveryMode = mode, };
        QueueScopeSettings(_currentOverrides with { DefaultDeliveryMode = mode, });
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

    private void SaveOutputLanguage(AppearanceLanguage language)
    {
        if (!CanMutateScopeSetting(CanEditOutputLanguage))
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { OutputLanguage = language, };
        QueueScopeSettings(_currentOverrides with { OutputLanguage = language, });
    }

    private void RefreshAgentAssignmentSnapshots()
    {
        var snapshots = _runtime?.State.AllRuntimes ?? [];
        var allowCreditsOverage = _runtime?.State.Preference.AllowCreditsOverage ?? false;
        var canInherit = CanInheritScopeSettings;
        var enabled = CanChangeScopeSettings;
        LoadAgentRoleEditors(snapshots, _currentOverrides, _parentOverrides, canInherit, enabled, allowCreditsOverage);
    }

    private void RefreshAgentAssignmentEditors(WorkspaceScopeSettings settings)
    {
        var snapshots = _runtime?.State.AllRuntimes ?? [];
        var allowCreditsOverage = _runtime?.State.Preference.AllowCreditsOverage ?? false;
        var canInherit = CanInheritScopeSettings;
        var enabled = !_switching && !IsBusy;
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
                canInherit, enabled, allowCreditsOverage);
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
            if (editor.ToOverride() is { } roleOverride)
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
        return !_applyingScopeSettings && !_applying && !_switching && CanChangeScopeSettings && canEdit;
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

    private void QueueScopeSettings(WorkspaceScopeOverrides overrides)
    {
        QueueScopeSettings(CurrentSettingsScope(), overrides);
    }

    private void QueueScopeSettings(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides)
    {
        if (CurrentSettingsScope() == scope)
        {
            _scopeSettingsLoadGeneration++;
            _currentOverrides = overrides;
            OnPropertyChanged(nameof(IsConnectionInherited));
            OnPropertyChanged(nameof(InheritedConnection));
            OnPropertyChanged(nameof(ShowConnectionPrompt));
        }

        _settingsSave = SaveScopeSettingsAfterAsync(_settingsSave, scope, overrides, ++_scopeSettingsSaveGeneration);
    }

    private async Task SaveScopeSettingsAfterAsync(Task previous, WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides,
        long generation)
    {
        await previous.ConfigureAwait(true);
        try
        {
            await Task.Run(() => _workspace.UpdateScopeSettingsAsync(scope, overrides, _windowCancellation)).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException
            or ArgumentException or InvalidOperationException or OperationCanceledException)
        {
            if (CurrentSettingsScope() == scope && generation == _scopeSettingsSaveGeneration
                && !_windowCancellation.IsCancellationRequested)
            {
                Status = exception.Message;
            }

            return;
        }

        foreach (var node in WorkspaceNodes.Where(node => scope.WorkspacePath is null || SameWorkspacePath(node.Path, scope.WorkspacePath)))
        {
            node.NextSynchronizationAt = null;
        }

        RequestCatalogRefresh();
        if (CurrentSettingsScope() != scope || generation != _scopeSettingsSaveGeneration)
        {
            return;
        }

        await LoadScopeSettingsAsync(true).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task InheritScopeConnectionAsync(CancellationToken cancellationToken)
    {
        if (!CanInheritScopeConnection || _switching || IsConnectionInherited || !CanChangeScopeSettings)
        {
            return;
        }

        var scope = CurrentSettingsScope();
        await _settingsSave.ConfigureAwait(true);
        if (CurrentSettingsScope() != scope)
        {
            return;
        }

        var overrides = _currentOverrides with { ConnectionId = null, ConnectionAccountId = null, };
        if (SelectedProject is { } project && InheritedConnection is { } parent
            && (project.Registration.ConnectionId != parent.Connection.Id
                || project.Registration.ConnectionAccountId != parent.Connection.AccountId)
            && (!parent.Connected || !await ChangeProjectConnectionAsync(project, parent, cancellationToken).ConfigureAwait(true)))
        {
            return;
        }

        QueueScopeSettings(scope, overrides);
        await _settingsSave.ConfigureAwait(true);
    }

    private bool MatchesGroupConnection(ConnectionObservation connection)
    {
        if (SelectedGroup is not { Provider: { } provider, } group || connection.Connection.Provider != provider)
        {
            return false;
        }

        var server = RepositoryIdentity.ServerLabel(provider, connection.Connection.ApiBaseUri);
        return string.Equals(server, group.Server, StringComparison.OrdinalIgnoreCase);
    }
}