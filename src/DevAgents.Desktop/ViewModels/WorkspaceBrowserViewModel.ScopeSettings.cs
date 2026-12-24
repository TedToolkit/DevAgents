// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.ScopeSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    private WorkspaceSettingsScope? _loadedSettingsScope;

    private WorkspaceScopeOverrides _currentOverrides = new();

    private WorkspaceScopeOverrides _effectiveOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY);

    private WorkspaceScopeOverrides _parentOverrides = new(
        ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS,
        DefaultIssueQuery: WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY);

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
            return IsScopeSettingsReady && !_switching && !IsBusy && _loadedSettingsScope == CurrentSettingsScope();
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditScopeInterval))]
    public partial bool InheritInterval { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditDefaultIssueQuery))]
    public partial bool InheritDefaultIssueQuery { get; set; } = true;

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

            _applyingScopeSettings = true;
            try
            {
                _currentOverrides = settings.Overrides;
                _effectiveOverrides = settings.Effective;
                _parentOverrides = settings.Parent;
                InheritInterval = CanInheritScopeSettings && settings.Overrides.IssueSyncIntervalSeconds is null;
                Interval = (settings.Effective.IssueSyncIntervalSeconds ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS)
                    .ToString(CultureInfo.InvariantCulture);
                InheritDefaultIssueQuery = CanInheritScopeSettings && settings.Overrides.DefaultIssueQuery is null;
                DefaultIssueQuery = settings.Effective.DefaultIssueQuery ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;
            }
            finally
            {
                _applyingScopeSettings = false;
            }

            OnPropertyChanged(nameof(HeaderConnection));
            OnPropertyChanged(nameof(HasConnectionScope));
            OnPropertyChanged(nameof(ProjectConnections));
            OnPropertyChanged(nameof(FilteredProjectConnections));
            OnPropertyChanged(nameof(CanInheritScopeSettings));
            OnPropertyChanged(nameof(CanInheritScopeConnection));
            OnPropertyChanged(nameof(CanEditScopeInterval));
            OnPropertyChanged(nameof(CanEditDefaultIssueQuery));
            OnPropertyChanged(nameof(IsConnectionInherited));
            OnPropertyChanged(nameof(InheritedConnection));
            OnPropertyChanged(nameof(ShowConnectionPrompt));
            IsScopeSettingsReady = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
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
        if (!_applyingScopeSettings && !_applying && !_switching && CanInheritScopeSettings && CanChangeScopeSettings)
        {
            var effectiveInterval = (value ? _parentOverrides.IssueSyncIntervalSeconds : _effectiveOverrides.IssueSyncIntervalSeconds)
                ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS;
            _applyingScopeSettings = true;
            try
            {
                _effectiveOverrides = _effectiveOverrides with { IssueSyncIntervalSeconds = effectiveInterval, };
                Interval = effectiveInterval.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _applyingScopeSettings = false;
            }

            QueueScopeSettings(_currentOverrides with
            {
                IssueSyncIntervalSeconds = value ? null : effectiveInterval,
            });
        }
    }

    partial void OnInheritDefaultIssueQueryChanged(bool value)
    {
        if (!_applyingScopeSettings && !_applying && !_switching && CanInheritScopeSettings && CanChangeScopeSettings)
        {
            var effectiveQuery = (value ? _parentOverrides.DefaultIssueQuery : _effectiveOverrides.DefaultIssueQuery)
                ?? WorkspaceScopeOverrides.DEFAULT_ISSUE_QUERY;
            _applyingScopeSettings = true;
            try
            {
                _effectiveOverrides = _effectiveOverrides with { DefaultIssueQuery = effectiveQuery, };
                DefaultIssueQuery = effectiveQuery;
            }
            finally
            {
                _applyingScopeSettings = false;
            }

            QueueScopeSettings(_currentOverrides with
            {
                DefaultIssueQuery = value ? null : effectiveQuery,
            });
        }
    }

    private void SaveDefaultIssueQuery(string query)
    {
        if (_applyingScopeSettings || _applying || _switching || !CanChangeScopeSettings || !CanEditDefaultIssueQuery)
        {
            return;
        }

        _effectiveOverrides = _effectiveOverrides with { DefaultIssueQuery = query, };
        QueueScopeSettings(_currentOverrides with { DefaultIssueQuery = query, });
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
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