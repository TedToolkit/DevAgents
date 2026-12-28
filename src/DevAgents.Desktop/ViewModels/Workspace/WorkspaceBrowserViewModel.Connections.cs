// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserViewModel.Connections.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

using Avalonia.Collections;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceBrowserViewModel
{
    public bool IsProjectReadyForActions
    {
        get
        {
            return !IsProjectLoading && HasConnectedProject && SelectedProject is { IsStartupPreview: false, };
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
    [NotifyPropertyChangedFor(nameof(PrepareButtonTooltip))]
    [NotifyPropertyChangedFor(nameof(HeaderConnection))]
    public partial IReadOnlyList<ConnectionObservation> Connections { get; set; } = [];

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
    [NotifyPropertyChangedFor(nameof(CanUseActiveContext))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(ScopeTitle))]
    public partial IReadOnlyList<WorkspaceProjectGroup> Groups { get; set; } = [];

    public IReadOnlyList<ConnectionObservation> ProjectConnections
    {
        get
        {
            if (SelectedProject is not { } project)
            {
                return HasSelectedGroup ? Connections.Where(MatchesGroupConnection).ToArray() : [];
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
            var connectionId = SelectedProject?.Registration.ConnectionId ?? ScopeSettings.EffectiveOverrides.ConnectionId;
            var accountId = SelectedProject is { } project
                ? project.Registration.ConnectionAccountId : ScopeSettings.EffectiveOverrides.ConnectionAccountId;
            return ProjectConnections.FirstOrDefault(item => item.Connection.Id == connectionId && item.Connection.AccountId == accountId);
        }
    }

    public bool HasConnectedProject
    {
        get
        {
            return SelectedProject is not null && HeaderConnection?.Connected == true
                && SelectedProject.Issues.State != IssueSyncState.Disconnected;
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
        else if (SelectedGroup is { Provider: { } provider, } group)
        {
            ConnectionProvider = provider;
            var connections = ProjectConnections;
            ConnectionServerAddress = connections.Count == 0 ? $"https://{group.Server}" : connections[0].Connection.ApiBaseUri.AbsoluteUri;
        }

        ConnectionsRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task ChooseProjectConnectionAsync(ConnectionObservation? connection, CancellationToken cancellationToken)
    {
        if (connection is null || !HasConnectionScope || _switching || !CanChangeScopeSettings || !ProjectConnections.Contains(connection))
        {
            return;
        }

        if (!connection.Connected)
        {
            EditConnection(connection);
            ConnectionsRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var scope = CurrentSettingsScope();
        await ScopeSettings.SettingsSave.ConfigureAwait(true);
        if (CurrentSettingsScope() != scope)
        {
            return;
        }

        var overrides = ScopeSettings.CurrentOverrides with
        {
            ConnectionId = connection.Connection.Id,
            ConnectionAccountId = connection.Connection.AccountId,
        };
        if (SelectedProject is not { } project)
        {
            QueueScopeSettings(scope, overrides);
            await ScopeSettings.SettingsSave.ConfigureAwait(true);
            return;
        }

        if (await ChangeProjectConnectionAsync(project, connection, cancellationToken).ConfigureAwait(true))
        {
            QueueScopeSettings(scope, overrides);
            await ScopeSettings.SettingsSave.ConfigureAwait(true);
        }

        if (!string.IsNullOrEmpty(Status) || !HasConnectedProject || SelectedProjectTab < ProjectTabIndex.SETTINGS)
        {
            return;
        }

        RunWithoutNavigationHistory(() => SelectedProjectTab = ProjectTabIndex.ISSUES);
        ReplaceCurrentNavigation();
    }

    private async Task<bool> ChangeProjectConnectionAsync(ProjectObservation project, ConnectionObservation connection,
        CancellationToken cancellationToken)
    {
        var registration = project.Registration with
        {
            ConnectionId = connection.Connection.Id,
            ConnectionAccountId = connection.Connection.AccountId,
        };
        var updated = false;
        await RunAsync(async () =>
        {
            await _workspace.UpdateSettingsAsync(registration, cancellationToken).ConfigureAwait(true);
            updated = true;
        }).ConfigureAwait(true);
        return updated;
    }

    private bool IsValidLinkConnection(ConnectionObservation? candidate)
    {
        return candidate is not null && LinkConnections.Any(item => item.Connection.Id == candidate.Connection.Id);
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
        return !_switching && SameWorkspacePath(RootDirectory, _workspace.State.Root)
            && SelectedProject is { IsStartupPreview: false, } project
            ? RunAsync(() => _workspace.RemoveAsync(project.Registration.Identity, cancellationToken))
            : Task.CompletedTask;
    }

    private void EnsureConnectedProjectTab()
    {
        if (SelectedProject is null || HasConnectedProject || SelectedProject.IsStartupPreview
            || _openingDirectTask || _openingDirectReview)
        {
            return;
        }

        var changed = false;
        RunWithoutNavigationHistory(() =>
        {
            if (IsIssueDetailOpen)
            {
                ResetIssueDetail();
                changed = true;
            }

            if (IsTaskDetailOpen && !IsProjectRefreshing && !SelectedProject.IsStartupPreview)
            {
                ResetTaskDetail();
                changed = true;
            }

            if (SelectedProjectTab is < 0 or >= ProjectTabIndex.SETTINGS)
            {
                return;
            }

            SelectedProjectTab = ProjectTabIndex.SETTINGS;
            changed = true;
        });

        if (!changed)
        {
            return;
        }

        ReplaceCurrentNavigation();
    }

    private Task RegisterCoreAsync(bool relink, CancellationToken cancellationToken)
    {
        if (_switching)
        {
            return Task.CompletedTask;
        }

        var generation = _workspaceGeneration;
        var originalEntry = SelectedEntry;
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
            if (generation != _workspaceGeneration || !ReferenceEquals(SelectedEntry, originalEntry))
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
}