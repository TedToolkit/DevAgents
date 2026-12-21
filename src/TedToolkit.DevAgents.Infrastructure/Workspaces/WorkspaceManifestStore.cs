// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Connections;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceManifestStore>]
public sealed class WorkspaceManifestStore(IConnectionCatalogStore connections, IGitCheckoutInspector git,
    ProjectRelinkReceiptStore relinks) : IWorkspaceManifestStore
{
    private const string LEGACY_FILE_NAME = "devagents.workspace.json";

    public async Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken)
    {
        return await connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceDocument> OpenAsync(string root, CancellationToken cancellationToken)
    {
        var checkouts = await git.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        var claim = await connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        await RecoverRelinksAsync(root, checkouts, cancellationToken).ConfigureAwait(false);
        await MigrateAsync(root, checkouts, claim, cancellationToken).ConfigureAwait(false);
        return await ReadProjectionAsync(root, checkouts, claim.Catalog, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken)
    {
        var catalog = await connections.ReadAsync(cancellationToken).ConfigureAwait(false);
        var checkouts = await git.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        return await ReadProjectionAsync(root, checkouts, catalog, cancellationToken).ConfigureAwait(false);
    }

    public async Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Validate(root, manifest);
        var claim = await connections.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var checkouts = await git.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        await RecoverRelinksAsync(root, checkouts, cancellationToken).ConfigureAwait(false);
        var current = await ReadProjectionAsync(root, checkouts, claim.Catalog, cancellationToken).ConfigureAwait(false);
        if (current.Revision != expectedRevision)
        {
            throw new InvalidOperationException("Project or Connection state changed. Reopen the workspace before making changes.");
        }

        var previous = current.Manifest.Projects.ToDictionary(item => item.CheckoutPath, StringComparer.Ordinal);
        var desired = new List<ProjectRegistration>(manifest.Projects.Count);
        foreach (var project in manifest.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            if (checkouts.All(item => item.RelativePath != project.CheckoutPath))
            {
                throw new InvalidOperationException("A registered project must be an independent Git checkout.");
            }

            var local = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
            if (local is not null && local.Identity != project.Identity)
            {
                throw new InvalidOperationException("The checkout has a different repository-local registration.");
            }

            if (local?.RelinkSource is not null && current.Manifest.Projects.All(item =>
                item.Identity != project.Identity || item.CheckoutPath == project.CheckoutPath))
            {
                throw new InvalidDataException("This checkout has a pending relink without an active application authorization.");
            }

            if (local?.RelinkDestination is not null && current.Manifest.Projects.All(item => item.Identity != project.Identity))
            {
                throw new InvalidOperationException("This checkout's project history was relocated. Open the owning checkout.");
            }

            var binding = manifest.Connections.FirstOrDefault(item => item.Id == project.ConnectionId);
            var expectedAccount = local?.ConnectionId == project.ConnectionId
                ? project.ExpectedAccountId ?? local.ExpectedAccountId
                : binding?.AccountId ?? project.ExpectedAccountId;
            var changedBinding = local is null || local.ConnectionId != project.ConnectionId || local.ExpectedAccountId != expectedAccount;
            if (changedBinding && binding is not null && (binding.AccountId != expectedAccount
                || binding.Provider != project.Identity.Provider || binding.ApiBaseUri != project.Identity.ApiBaseUri))
            {
                throw new InvalidOperationException("The project's selected Connection has incompatible repository authority.");
            }

            desired.Add(project with
            {
                ProjectStateId = local?.ProjectStateId ?? NonemptyId(project.ProjectStateId),
                ExpectedAccountId = expectedAccount,
            });
        }

        var changed = desired.Where(project => !previous.TryGetValue(project.CheckoutPath, out var old)
            || !SameRegistration(old, project)).ToArray();
        foreach (var project in changed)
        {
            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            await RepositoryLocalProjectStore.PrepareAsync(checkout, project, cancellationToken).ConfigureAwait(false);
            var prior = previous.Values.FirstOrDefault(item =>
                item.Identity == project.Identity && item.CheckoutPath != project.CheckoutPath);
            if (prior is not null && prior.ProjectStateId != project.ProjectStateId)
            {
                throw new InvalidOperationException("The replacement checkout has a different local project history.");
            }

            if (prior is not null)
            {
                RepositoryLocalProjectStore.RequireRelinkIdle(WorkspacePaths.Resolve(root, prior.CheckoutPath));
            }
        }

        await MergeConnectionsAsync(claim, manifest.Connections, cancellationToken).ConfigureAwait(false);
        foreach (var project in changed)
        {
            var checkout = WorkspacePaths.Resolve(root, project.CheckoutPath);
            var prior = previous.Values.FirstOrDefault(item =>
                item.Identity == project.Identity && item.CheckoutPath != project.CheckoutPath);
            if (prior is null)
            {
                await RepositoryLocalProjectStore.WriteAsync(checkout, project, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var receipt = await relinks.BeginAsync(WorkspacePaths.Resolve(root, prior.CheckoutPath), checkout, project,
                    cancellationToken).ConfigureAwait(false);
                await CompleteRelinkAsync(receipt, false, cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var removed in previous.Values.Where(item => desired.All(project => project.CheckoutPath != item.CheckoutPath)))
        {
            await RepositoryLocalProjectStore.RemoveAsync(WorkspacePaths.Resolve(root, removed.CheckoutPath), cancellationToken)
                .ConfigureAwait(false);
        }

        return await ReadProjectionAsync(root, checkouts, claim.Catalog, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecoverRelinksAsync(string root, IReadOnlyList<GitCheckout> checkouts, CancellationToken cancellationToken)
    {
        var paths = checkouts.Select(checkout => WorkspacePaths.Resolve(root, checkout.RelativePath)).ToHashSet(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var receipt in await relinks.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (paths.Contains(receipt.Source) || paths.Contains(receipt.Destination))
            {
                await CompleteRelinkAsync(receipt, true, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task CompleteRelinkAsync(ProjectRelinkReceiptStore.RelinkReceipt receipt, bool reopening,
        CancellationToken cancellationToken)
    {
        try
        {
            await RepositoryLocalProjectStore.RelinkAsync(receipt.Source, receipt.Destination, receipt.Project, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException
            or UnauthorizedAccessException or JsonException)
        {
            if (!await RepositoryLocalProjectStore.CanAbandonRelinkAsync(receipt.Source, receipt.Destination, receipt.Project,
                CancellationToken.None).ConfigureAwait(false))
            {
                throw;
            }

            relinks.Complete(receipt);
            if (reopening)
            {
                return;
            }

            throw;
        }

        relinks.Complete(receipt);
    }

    private static async Task<WorkspaceDocument> ReadProjectionAsync(string root, IReadOnlyList<GitCheckout> checkouts,
        ConnectionCatalog catalog, CancellationToken cancellationToken)
    {
        var projects = new List<ProjectRegistration>();
        foreach (var checkout in checkouts.OrderBy(item => item.RelativePath, StringComparer.Ordinal))
        {
            var registration = await RepositoryLocalProjectStore.ReadAsync(WorkspacePaths.Resolve(root, checkout.RelativePath),
                checkout.RelativePath, cancellationToken).ConfigureAwait(false);
            if (registration is not null)
            {
                projects.Add(registration);
            }
        }

        var bindings = catalog.Connections.OrderBy(item => item.Id)
            .Select(item => new GitHubConnection(item.Id, item.Provider, item.ApiBaseUri, item.AccountId, item.LastKnownLogin)
            { CredentialId = item.CredentialId, }).ToArray();
        var workspaceId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(WorkspacePaths.Resolve(root, "."))).AsSpan(0, 16));
        var manifest = new WorkspaceManifest(1, workspaceId, bindings, projects);
        Validate(root, manifest);
        var revisionBytes = JsonSerializer.SerializeToUtf8Bytes(new { catalog.Revision, Manifest = manifest, },
            RepositoryLocalProjectStore.Json);
        return new(manifest, Convert.ToHexString(SHA256.HashData(revisionBytes)));
    }

    private static async Task MigrateAsync(string root, IReadOnlyList<GitCheckout> checkouts, IConnectionCatalogClaim claim,
        CancellationToken cancellationToken)
    {
        var checkoutPaths = checkouts.ToDictionary(item => WorkspacePaths.Resolve(root, item.RelativePath), item => item.RelativePath,
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var sourceDirectories = new HashSet<string>(checkoutPaths.Keys, checkoutPaths.Comparer);
        for (var ancestor = new DirectoryInfo(root); ancestor is not null; ancestor = ancestor.Parent)
        {
            sourceDirectories.Add(ancestor.FullName);
        }

        var migrations = new Dictionary<string, ProjectRegistration>(checkoutPaths.Comparer);
        var legacyConnections = new Dictionary<Guid, GitHubConnection>();
        foreach (var sourceDirectory in sourceDirectories)
        {
            var paths = new List<string>() { Path.Combine(sourceDirectory, LEGACY_FILE_NAME), };
            var gitDirectory = new DirectoryInfo(Path.Combine(sourceDirectory, ".git"));
            if (gitDirectory.Exists && gitDirectory.LinkTarget is null)
            {
                paths.Add(Path.Combine(gitDirectory.FullName, LEGACY_FILE_NAME));
            }
            else if (checkoutPaths.ContainsKey(sourceDirectory) && File.Exists(gitDirectory.FullName))
            {
                try
                {
                    var metadata = await GitCheckoutInspector.WorkspaceMetadataDirectoryAsync(sourceDirectory, cancellationToken)
                        .ConfigureAwait(false);
                    paths.Add(Path.Combine(metadata, LEGACY_FILE_NAME));
                }
                catch (ArgumentException)
                {
                    // The legacy store never wrote into a separate Git directory outside its checkout.
                }
            }

            foreach (var path in paths)
            {
                var legacy = await RepositoryLocalProjectStore.ReadAsync<WorkspaceManifest>(path, cancellationToken).ConfigureAwait(false);
                if (legacy is null)
                {
                    continue;
                }

                Validate(sourceDirectory, legacy);
                var applicableConnections = new HashSet<Guid>();
                foreach (var project in legacy.Projects)
                {
                    var checkout = WorkspacePaths.Resolve(sourceDirectory, project.CheckoutPath);
                    if (!checkoutPaths.TryGetValue(checkout, out var relative))
                    {
                        continue;
                    }

                    var binding = legacy.Connections.FirstOrDefault(item => item.Id == project.ConnectionId);
                    var migrated = project with
                    {
                        CheckoutPath = relative,
                        ProjectStateId = legacy.WorkspaceId,
                        ExpectedAccountId = project.ExpectedAccountId ?? binding?.AccountId,
                    };
                    if (migrations.TryGetValue(checkout, out var previous) && !SameRegistration(previous, migrated))
                    {
                        throw new InvalidDataException("Multiple legacy Workspaces contain different registrations for the same checkout.");
                    }

                    migrations[checkout] = migrated;
                    applicableConnections.Add(project.ConnectionId);
                }

                foreach (var connection in legacy.Connections.Where(item =>
                    sourceDirectory == root || applicableConnections.Contains(item.Id)))
                {
                    if (legacyConnections.TryGetValue(connection.Id, out var previous)
                        && (previous.Provider != connection.Provider || previous.ApiBaseUri != connection.ApiBaseUri
                            || previous.AccountId != connection.AccountId))
                    {
                        throw new InvalidDataException("Legacy Workspaces contain conflicting Connection identities.");
                    }

                    legacyConnections[connection.Id] = connection with { CredentialId = null, };
                }
            }
        }

        var pending = new List<KeyValuePair<string, ProjectRegistration>>();
        foreach (var migration in migrations)
        {
            var existing = await RepositoryLocalProjectStore.ReadConfigurationAsync(migration.Key, cancellationToken).ConfigureAwait(false);
            if (existing is null)
            {
                await RepositoryLocalProjectStore.PrepareAsync(migration.Key, migration.Value, cancellationToken).ConfigureAwait(false);
                pending.Add(migration);
            }
            else if (existing.Identity != migration.Value.Identity || existing.ProjectStateId != migration.Value.ProjectStateId)
            {
                throw new InvalidDataException("The repository-local registration conflicts with legacy Workspace history.");
            }
        }

        await MergeConnectionsAsync(claim, legacyConnections.Values, cancellationToken, preserveExisting: true).ConfigureAwait(false);
        foreach (var migration in pending)
        {
            await RepositoryLocalProjectStore.WriteAsync(migration.Key, migration.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task MergeConnectionsAsync(IConnectionCatalogClaim claim, IEnumerable<GitHubConnection> desired,
        CancellationToken cancellationToken, bool preserveExisting = false)
    {
        var catalog = claim.Catalog;
        var bindings = catalog.Connections.ToDictionary(item => item.Id);
        foreach (var connection in desired)
        {
            if (catalog.RemovedConnectionIds.Contains(connection.Id))
            {
                continue;
            }

            if (bindings.TryGetValue(connection.Id, out var existing))
            {
                if (existing.Provider != connection.Provider || existing.ApiBaseUri != connection.ApiBaseUri
                    || existing.AccountId != connection.AccountId)
                {
                    if (preserveExisting)
                    {
                        continue;
                    }

                    throw new InvalidDataException("The Connection identity conflicts with the application catalog.");
                }

                if (!preserveExisting)
                {
                    bindings[connection.Id] = existing with { LastKnownLogin = connection.LastKnownLogin, };
                }
            }
            else
            {
                bindings.Add(connection.Id, new(connection.Id, connection.Provider, connection.ApiBaseUri, connection.AccountId,
                    connection.LastKnownLogin, connection.LastKnownLogin, connection.CredentialId ?? connection.Id));
            }
        }

        if (bindings.Count != catalog.Connections.Length || catalog.Connections.Any(item => bindings[item.Id] != item))
        {
            await claim.WriteAsync(catalog with { Connections = [.. bindings.Values,], }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Guid NonemptyId(in Guid value)
    {
        return value == Guid.Empty ? Guid.NewGuid() : value;
    }

    private static bool SameRegistration(ProjectRegistration left, ProjectRegistration right)
    {
        return JsonSerializer.SerializeToUtf8Bytes(left, RepositoryLocalProjectStore.Json)
            .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right, RepositoryLocalProjectStore.Json));
    }

    private static void Validate(string root, WorkspaceManifest manifest)
    {
        if (manifest.SchemaVersion != 1 || manifest.WorkspaceId == Guid.Empty || manifest.Connections is null || manifest.Projects is null)
        {
            throw new InvalidDataException("Unsupported or malformed Workspace data.");
        }

        var connections = new HashSet<Guid>();
        foreach (var connection in manifest.Connections)
        {
            if (connection is null || connection.Id == Guid.Empty || !connections.Add(connection.Id) || connection.AccountId <= 0
                || !ValidIdentity(connection.Provider, connection.ApiBaseUri) || string.IsNullOrWhiteSpace(connection.LastKnownLogin))
            {
                throw new InvalidDataException("Invalid or duplicate Connection.");
            }
        }

        var identities = new HashSet<RepositoryIdentity>();
        var paths = new HashSet<string>(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var project in manifest.Projects)
        {
            if (project is null || project.Identity is null || !identities.Add(project.Identity)
                || !ValidIdentity(project.Identity.Provider, project.Identity.ApiBaseUri) || project.Identity.RepositoryId <= 0
                || project.ConnectionId == Guid.Empty || project.ExpectedAccountId is <= 0
                || project.LastKnownOwnerId <= 0 || project.IssueSyncIntervalSeconds <= 0
                || string.IsNullOrWhiteSpace(project.LastKnownFullName) || string.IsNullOrWhiteSpace(project.LastKnownDefaultBranch)
                || string.IsNullOrWhiteSpace(project.RemoteName) || project.Intake?.RequiredLabelIds is null
                || project.Intake.RequiredLabelIds.Any(id => id <= 0)
                || project.Intake.MilestoneId is <= 0 || project.Intake.AssigneeId is <= 0
                || !Enum.IsDefined(project.Intake.AssigneeMode)
                || (project.Intake.AssigneeMode == AssigneeMode.SpecificAccount && project.Intake.AssigneeId is null)
                || !paths.Add(WorkspacePaths.Resolve(root, project.CheckoutPath)))
            {
                throw new InvalidDataException("Invalid or duplicate project registration.");
            }
        }
    }

    private static bool ValidIdentity(RepositoryPlatform provider, Uri address)
    {
        return Enum.IsDefined(provider) && address is { IsAbsoluteUri: true, } && address.Scheme is "https" or "http"
            && string.IsNullOrEmpty(address.UserInfo) && string.IsNullOrEmpty(address.Query) && string.IsNullOrEmpty(address.Fragment);
    }
}