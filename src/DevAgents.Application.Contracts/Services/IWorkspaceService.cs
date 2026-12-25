// -----------------------------------------------------------------------
// <copyright file="IWorkspaceService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IWorkspaceService
{
    WorkspaceState State { get; }

    event EventHandler? StateChanged;

    Task OpenAsync(string root, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecentWorkspace>> ReadRecentWorkspacesAsync(CancellationToken cancellationToken);

    Task<WorkspaceCatalogPreview> ReadCatalogDirectoryAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceCatalogPreview> ReadCatalogContentAsync(string root, WorkspaceCatalogPreview directory,
        CancellationToken cancellationToken);

    Task<WorkspaceCatalogPreview> ReadCatalogPreviewAsync(string root, CancellationToken cancellationToken);

    Task<WorkspaceCatalogPreview> SynchronizeCatalogAsync(string root, CancellationToken cancellationToken,
        IProgress<ProjectObservation>? progress = null, WorkspaceCatalogPreview? directory = null);

    Task<WorkspaceScopeSettings> ReadScopeSettingsAsync(WorkspaceSettingsScope scope, CancellationToken cancellationToken);

    Task UpdateScopeSettingsAsync(WorkspaceSettingsScope scope, WorkspaceScopeOverrides overrides, CancellationToken cancellationToken);

    Task RenameRecentWorkspaceAsync(string path, string name, CancellationToken cancellationToken);

    Task ForgetRecentWorkspaceAsync(string path, CancellationToken cancellationToken);

    Task DiscoverAsync(CancellationToken cancellationToken);

    string ResolveExecutionDirectory(string? relativePath);

    Task CloseAsync(CancellationToken cancellationToken);

    Task LoadConnectionsAsync(CancellationToken cancellationToken);

    Task RenameConnectionAsync(Guid id, string displayName, CancellationToken cancellationToken);

    Task RemoveConnectionAsync(Guid id, CancellationToken cancellationToken);

    bool IsCompatibleConnection(GitRemote remote, ProviderConnection connection);

    Task ConnectAsync(string token, bool allowSessionOnly, Guid? reconnect, CancellationToken cancellationToken,
        WorkspaceRemoteSelection? selection = null,
        RepositoryPlatform provider = RepositoryPlatform.GitHub,
        string? serverAddress = null, string? displayName = null, bool deferSynchronization = false);

    Task SignInWithGitHubAsync(IProgress<GitHubDeviceSignInChallenge> challenge, bool allowSessionOnly, Guid? reconnect,
        string? displayName, CancellationToken cancellationToken, bool deferSynchronization = false);

    Task ConfigureRemoteAsync(string root, string relativePath, RepositoryPlatform provider, string address,
        CancellationToken cancellationToken);

    Task<GitCheckout> InspectCheckoutAsync(string checkout, CancellationToken cancellationToken);

    Task<RepositoryIdentity> RegisterAsync(string checkout, string remoteName, Guid connectionId, bool relink,
        CancellationToken cancellationToken, WorkspaceRemoteSelection? selection = null);

    Task RemoveAsync(RepositoryIdentity identity, CancellationToken cancellationToken);

    Task UpdateSettingsAsync(ProjectRegistration registration, CancellationToken cancellationToken);

    Task<ProjectSetupObservation> SaveProjectSetupAsync(RepositoryIdentity identity, ProjectSetupConfiguration configuration,
        CancellationToken cancellationToken, string? branch = null);

    Task<ProjectSetupObservation> InspectProjectSetupBranchAsync(RepositoryIdentity identity, string branch,
        CancellationToken cancellationToken);

    Task RefreshAsync(RepositoryIdentity identity, CancellationToken cancellationToken);

    Task RefreshIfDueAsync(RepositoryIdentity identity, CancellationToken cancellationToken);

    Task MonitorAsync(CancellationToken cancellationToken);

#pragma warning disable RCS1231 // Interface implementation is async and cannot take an in parameter.
    Task<IReadOnlyList<string>> ListBranchesAsync(RepositoryIdentity identity, CancellationToken cancellationToken)
#pragma warning restore RCS1231
    {
        return Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }
}