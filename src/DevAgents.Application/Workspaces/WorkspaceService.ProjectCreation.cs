// -----------------------------------------------------------------------
// <copyright file="WorkspaceService.ProjectCreation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Application.Workspaces;

public sealed partial class WorkspaceService
{
    internal async Task<IReadOnlyList<string>> ListProjectGroupsAsync(Guid connectionId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        IProjectProvider provider;
        Uri endpoint;
        string token;
        try
        {
            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var connection = Connection(connectionId);
            endpoint = connection.ApiBaseUri;
            provider = Provider(connection.Provider);
            token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }

        return await provider.ListProjectGroupsAsync(endpoint, token, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<ProjectDestinations> ProjectDestinationsAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        await LoadConnectionsAsync(cancellationToken).ConfigureAwait(false);
        var accounts = ProjectLocations.ConnectedAccounts(scope, State.Connections);
        if (scope.WorkspacePath is not null)
        {
            return new(accounts, [scope.WorkspacePath,]);
        }

        var recent = await ReadRecentWorkspacesAsync(cancellationToken).ConfigureAwait(false);
        var roots = recent.Where(item => item.Available).Select(item => item.Path).ToArray();
        return new(accounts, roots.Length > 0 ? roots : [Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "DevAgentsProjects"),]);
    }

    internal async Task<RepositoryIdentity> ProvisionAsync(ProjectLaunchPlan plan, Func<ProjectLaunchPlan, Task> checkpoint,
        CancellationToken cancellationToken)
    {
        if (plan.ApprovedAt is null || plan.OperationId == Guid.Empty)
        {
            throw new InvalidOperationException("Review and approve the project in Chat first.");
        }

        if (Directory.Exists(Path.Combine(plan.Root, ".git")) || File.Exists(Path.Combine(plan.Root, ".git")))
        {
            throw new InvalidOperationException("Select a workspace folder outside a Git checkout.");
        }

        Directory.CreateDirectory(plan.Root);
        if (!WorkspacePaths.SamePath(State.Root, plan.Root))
        {
            await OpenAsync(plan.Root, cancellationToken).ConfigureAwait(false);
        }

        var root = WorkspacePaths.NormalizeScopePath(plan.Root);
        RepositoryIdentity identity;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_root != root || !WorkspacePaths.SamePath(
                    await git.ResolveWorkspaceRootAsync(plan.Root, cancellationToken).ConfigureAwait(false), plan.Root))
            {
                throw new InvalidOperationException("Choose a workspace outside existing repositories.");
            }

            await ReloadCatalogAsync(cancellationToken).ConfigureAwait(false);
            var connection = Connection(plan.Account.Id);
            if (connection.AccountId != plan.Account.AccountId || connection.Provider != plan.Account.Provider
                || connection.ApiBaseUri != plan.Account.ApiBaseUri || connection.LastKnownLogin != plan.Account.LastKnownLogin)
            {
                throw new InvalidOperationException("The approved account changed. Request a new plan.");
            }

            var token = await GetVerifiedTokenAsync(connection, cancellationToken).ConfigureAwait(false);
            var authority = await RequireCurrentConnectionAsync(connection, cancellationToken).ConfigureAwait(false);
            await using var authorityLifetime = authority.ConfigureAwait(false);
            _ = await RequireClaimedCredentialAsync(connection, token, cancellationToken).ConfigureAwait(false);
            identity = await CreateAndPublishAsync(plan, token, checkpoint, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseGate();
        }

        var folder = plan.RelativePath ?? plan.Name;
        var selection = new WorkspaceRemoteSelection(root, folder, "origin", plan.FullName) { ExpectedIdentity = identity, };
        var registered = await RegisterAsync(plan.Checkout, "origin", plan.Account.Id, false, cancellationToken, selection)
            .ConfigureAwait(false);
        var setup = new ProjectSetupConfiguration(ProjectStarter.VERIFICATION_PATH, ["/README.md", "docs/product/**",],
            ["docs/principles/**",], ["docs/architecture/**",], ["docs/development/verification.md",],
            ["docs/development/commits.md",], []);
        _ = await SaveProjectSetupAsync(registered, setup, cancellationToken).ConfigureAwait(false);
        return registered;
    }

    private async Task<RepositoryIdentity> CreateAndPublishAsync(ProjectLaunchPlan plan, string token,
        Func<ProjectLaunchPlan, Task> checkpoint, CancellationToken cancellationToken)
    {
        if (File.Exists(plan.Checkout) || (plan.RepositoryId is null && Directory.Exists(plan.Checkout)))
        {
            throw new InvalidOperationException("The destination already exists. Move it aside or revise the project name.");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(plan.Checkout)!);
        var account = plan.Account;
        var provider = Provider(account.Provider);
        var repository = plan.RepositoryId is { } id
            ? await provider.GetRepositoryAsync(account.ApiBaseUri, id, token, cancellationToken).ConfigureAwait(false)
            : await CreateOrRecoverAsync(provider, plan, token, cancellationToken).ConfigureAwait(false);
        if (repository.IsPrivate is { } visibility && visibility != plan.IsPrivate)
        {
            throw new InvalidOperationException("Repository visibility changed. Check it before publishing any files.");
        }

        if (repository.Id <= 0 || (plan.RepositoryId.HasValue && repository.Id != plan.RepositoryId)
            || !string.Equals(repository.FullName, plan.FullName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The provider returned a different repository. Check its identity before continuing.");
        }

        var identity = new RepositoryIdentity(account.Provider, account.ApiBaseUri, repository.Id);
        if (plan.RepositoryId is null)
        {
            plan = plan with { RepositoryId = repository.Id, };
            await checkpoint(plan).ConfigureAwait(false);
        }

        if (!plan.Published)
        {
            var remote = ProviderEndpoints.RepositoryFetchUri(identity, plan.FullName);
            await git.InitializeProjectAsync(plan, remote, token, revision =>
            {
                plan = plan with { ApprovedRevision = revision, };
                return checkpoint(plan);
            }, cancellationToken).ConfigureAwait(false);
            await checkpoint(plan with { Published = true, }).ConfigureAwait(false);
        }

        await provider.EnsureDefaultBranchAsync(account.ApiBaseUri, repository.Id, plan.DefaultBranch, token, cancellationToken)
            .ConfigureAwait(false);
        return identity;
    }

    private static async Task<NativeRepository> CreateOrRecoverAsync(IProjectProvider provider, ProjectLaunchPlan plan, string token,
        CancellationToken cancellationToken)
    {
        try
        {
            return await provider.CreateRepositoryAsync(plan.Account.ApiBaseUri, plan, token, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProviderReadException failure) when (!failure.AuthorityInvalid && !cancellationToken.IsCancellationRequested)
        {
            var existing = await provider.FindRepositoryAsync(plan.Account.ApiBaseUri, plan.FullName, token, cancellationToken)
                .ConfigureAwait(false);
            if (existing.Description == plan.CreationMarker)
            {
                return existing;
            }

            throw new InvalidOperationException("This name is already taken. Request a different repository name.", failure);
        }
    }
}