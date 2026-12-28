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
    internal async Task<ProjectDestinations> ProjectDestinationsAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        await LoadConnectionsAsync(cancellationToken).ConfigureAwait(false);
        var accounts = State.Connections.Where(item => item.Connected).Select(item => item.Connection)
            .Where(item => scope.Provider is null || (item.Provider == scope.Provider
                && RepositoryIdentity.ServerLabel(item.Provider, item.ApiBaseUri).Equals(scope.Server, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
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
        if (plan.ApprovedAt is null)
        {
            throw new InvalidOperationException("Review and approve the project in Chat first.");
        }

        Directory.CreateDirectory(plan.Root);
        if (!WorkspacePaths.SamePath(State.Root, plan.Root))
        {
            await OpenAsync(plan.Root, cancellationToken).ConfigureAwait(false);
        }

        RepositoryIdentity identity;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!WorkspacePaths.SamePath(_root, plan.Root) || !WorkspacePaths.SamePath(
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

        var selection = new WorkspaceRemoteSelection(plan.Root, plan.Name, "origin", plan.FullName) { ExpectedIdentity = identity, };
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
        if (!plan.Published && (File.Exists(plan.Checkout) || Directory.Exists(plan.Checkout)))
        {
            throw new InvalidOperationException("The destination already exists. Move it aside or revise the project name.");
        }

        var account = plan.Account;
        var provider = Provider(account.Provider);
        var repository = plan.RepositoryId is { } id
            ? await provider.GetRepositoryAsync(account.ApiBaseUri, id, token, cancellationToken).ConfigureAwait(false)
            : await provider.CreateRepositoryAsync(account.ApiBaseUri, plan, token, cancellationToken).ConfigureAwait(false);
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
            await git.InitializeProjectAsync(plan, remote, token, cancellationToken).ConfigureAwait(false);
            await checkpoint(plan with { Published = true, }).ConfigureAwait(false);
        }

        return identity;
    }
}