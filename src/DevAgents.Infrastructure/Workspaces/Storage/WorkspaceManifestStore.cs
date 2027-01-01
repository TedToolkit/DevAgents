// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceManifestStore>]
public sealed class WorkspaceManifestStore(
    IGitCheckoutInspector git,
    ProjectRelinkReceiptStore relinks,
    IOptions<WorkspaceServiceOptions>? workspaceOptions = null) : IWorkspaceManifestStore
{
    private const string LEGACY_FILE_NAME = "devagents.workspace.json";

    private readonly WorkspaceServiceOptions _workspaceOptions = workspaceOptions?.Value ?? new();

    public Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken)
    {
        return relinks.ClaimAsync(cancellationToken);
    }

    public Task<bool> MatchesProjectBindingAsync(string checkout, ProjectRegistration project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        return RepositoryLocalProjectStore.MatchesProjectBindingAsync(checkout, project, cancellationToken);
    }

    public Task<WorkspaceDocument?> PreviewAsync(string root, CancellationToken cancellationToken)
    {
        return PreviewAsync(root, null, cancellationToken);
    }

    public async Task<WorkspaceDocument?> PreviewAsync(string root, IProgress<GitCheckout>? progress, CancellationToken cancellationToken)
    {
        var checkouts = progress is null ? await git.PreviewAsync(root, cancellationToken).ConfigureAwait(false)
            : await git.PreviewAsync(root, progress, cancellationToken).ConfigureAwait(false);
        if (checkouts.Count == 0)
        {
            return null;
        }

        var document = await ReadProjectionAsync(root, checkouts, _workspaceOptions.ResolveParallelism(), cancellationToken, true)
            .ConfigureAwait(false);
        return document with { Checkouts = checkouts, };
    }

    public Task<WorkspaceDocument> OpenAsync(string root, CancellationToken cancellationToken)
    {
        return OpenAsync(root, null, cancellationToken);
    }

    public async Task<WorkspaceDocument> OpenAsync(string root, IProgress<GitCheckout>? progress, CancellationToken cancellationToken)
    {
        var checkouts = await git.DiscoverAsync(root, progress, cancellationToken).ConfigureAwait(false);
        var claim = await relinks.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        await RecoverRelinksAsync(root, checkouts, cancellationToken).ConfigureAwait(false);
        var legacy = await MigrateAsync(root, checkouts, cancellationToken).ConfigureAwait(false);
        var document = await ReadProjectionAsync(root, checkouts, _workspaceOptions.ResolveParallelism(), cancellationToken)
            .ConfigureAwait(false);
        return document with { LegacyConnections = legacy, Checkouts = checkouts, };
    }

    public async Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken)
    {
        var checkouts = await git.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        return await ReadProjectionAsync(root, checkouts, _workspaceOptions.ResolveParallelism(), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Validate(root, manifest);
        if (manifest.SchemaVersion != 2)
        {
            throw new InvalidDataException("Write a repository-local Workspace projection.");
        }

        var claim = await relinks.ClaimAsync(cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var checkouts = await git.DiscoverAsync(root, cancellationToken).ConfigureAwait(false);
        await RecoverRelinksAsync(root, checkouts, cancellationToken).ConfigureAwait(false);
        var current = await ReadProjectionAsync(root, checkouts, _workspaceOptions.ResolveParallelism(), cancellationToken)
            .ConfigureAwait(false);
        if (current.Revision != expectedRevision)
        {
            throw new InvalidOperationException("Project or Connection state changed. Reopen the workspace before making changes.");
        }

        var previous = current.Manifest.Projects.ToDictionary(item => item.Identity);
        var desired = new List<ProjectRegistration>(manifest.Projects.Count);
        var changes = new List<(ProjectRegistration Project, string Checkout, string? RelinkSource)>();
        foreach (var project in manifest.Projects)
        {
            cancellationToken.ThrowIfCancellationRequested();
            previous.TryGetValue(project.Identity, out var prior);
            var relinking = prior is not null && prior.CheckoutPath != project.CheckoutPath;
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

            if (local?.RelinkSource is not null && !relinking)
            {
                throw new InvalidDataException("This checkout has a pending relink without an active application authorization.");
            }

            if (local?.RelinkDestination is not null && prior is null)
            {
                throw new InvalidOperationException("This checkout's project history was relocated. Open the owning checkout.");
            }

            var registration = project with
            {
                ProjectStateId = local?.ProjectStateId ?? (project.ProjectStateId == Guid.Empty ? Guid.NewGuid() : project.ProjectStateId),
                TargetBranchOverride = null,
                Intake = IssueIntakeRule.Default,
            };
            desired.Add(registration);
            if (relinking && prior!.ProjectStateId != registration.ProjectStateId)
            {
                throw new InvalidOperationException("The replacement checkout has a different local project history.");
            }

            if (prior is null || prior != registration)
            {
                changes.Add((registration, checkout, relinking ? WorkspacePaths.Resolve(root, prior!.CheckoutPath) : null));
            }
        }

        foreach (var (project, checkout, source) in changes)
        {
            await RepositoryLocalProjectStore.PrepareAsync(checkout, project, cancellationToken).ConfigureAwait(false);
            if (source is not null)
            {
                RepositoryLocalProjectStore.RequireRelinkIdle(source);
            }
        }

        foreach (var (project, checkout, source) in changes)
        {
            if (source is null)
            {
                await RepositoryLocalProjectStore.WriteAsync(checkout, project, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var receipt = await relinks.BeginAsync(source, checkout, project, cancellationToken).ConfigureAwait(false);
                await CompleteRelinkAsync(receipt, false, cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var removed in previous.Values.Where(item => desired.All(project => project.Identity != item.Identity)))
        {
            await RepositoryLocalProjectStore.RemoveAsync(WorkspacePaths.Resolve(root, removed.CheckoutPath), cancellationToken)
                .ConfigureAwait(false);
        }

        return CreateProjection(root, desired.OrderBy(item => item.CheckoutPath, StringComparer.Ordinal).ToArray());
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
        int maxDegreeOfParallelism, CancellationToken cancellationToken, bool preview = false)
    {
        var ordered = checkouts.OrderBy(item => item.RelativePath, StringComparer.Ordinal).ToArray();
        var projects = new ProjectRegistration?[ordered.Length];
        var options = new ParallelOptions()
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = maxDegreeOfParallelism,
        };
        await Parallel.ForEachAsync(Enumerable.Range(0, ordered.Length), options, async (index, token) =>
        {
            var checkout = ordered[index];
            var directory = WorkspacePaths.Resolve(root, checkout.RelativePath);
            try
            {
                projects[index] = preview
                    ? await RepositoryLocalProjectStore.ReadPreviewAsync(directory, checkout.RelativePath, token).ConfigureAwait(false)
                    : await RepositoryLocalProjectStore.ReadAsync(directory, checkout.RelativePath, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (preview && exception is IOException or InvalidDataException
                or InvalidOperationException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                // The authoritative scan validates registration and reports any real storage errors.
            }
        }).ConfigureAwait(false);

        return CreateProjection(root, projects.OfType<ProjectRegistration>().ToArray());
    }

    private static WorkspaceDocument CreateProjection(string root, IReadOnlyList<ProjectRegistration> projects)
    {
        var workspaceId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(WorkspacePaths.Resolve(root, "."))).AsSpan(0, 16));
        var manifest = new WorkspaceManifest(2, workspaceId, projects);
        Validate(root, manifest);
        var revisionBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, RepositoryLocalProjectStore.Json);
        return new(manifest, Convert.ToHexString(SHA256.HashData(revisionBytes)));
    }

    private static async Task<IReadOnlyList<ProviderConnection>> MigrateAsync(string root, IReadOnlyList<GitCheckout> checkouts,
        CancellationToken cancellationToken)
    {
        var checkoutPaths = checkouts.ToDictionary(item => WorkspacePaths.Resolve(root, item.RelativePath), item => item.RelativePath,
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var sourceDirectories = new HashSet<string>(checkoutPaths.Comparer);
        foreach (var directory in checkoutPaths.Keys.Append(root))
        {
            for (var ancestor = new DirectoryInfo(directory); ancestor is not null && sourceDirectories.Add(ancestor.FullName);
                ancestor = ancestor.Parent)
            {
            }
        }

        var migrations = new Dictionary<string, ProjectRegistration>(checkoutPaths.Comparer);
        var legacyConnections = new Dictionary<Guid, ProviderConnection>();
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

                    var binding = legacy.Connections?.FirstOrDefault(item => item.Id == project.ConnectionId);
                    var migrated = project with
                    {
                        CheckoutPath = relative,
                        ProjectStateId = legacy.WorkspaceId,
                        ConnectionAccountId = binding?.AccountId ?? project.ConnectionAccountId,
                    };
                    if (migrations.TryGetValue(checkout, out var previous) && previous != migrated)
                    {
                        throw new InvalidDataException("Multiple legacy Workspaces contain different registrations for the same checkout.");
                    }

                    migrations[checkout] = migrated;
                    applicableConnections.Add(project.ConnectionId);
                }

                foreach (var connection in (legacy.Connections ?? []).Where(item =>
                    sourceDirectory == root || applicableConnections.Contains(item.Id)))
                {
                    if (legacyConnections.TryGetValue(connection.Id, out var previous)
                        && (previous.Provider != connection.Provider || previous.ApiBaseUri != connection.ApiBaseUri
                            || previous.AccountId != connection.AccountId))
                    {
                        throw new InvalidDataException("Legacy Workspaces contain conflicting Connection identities.");
                    }

                    legacyConnections[connection.Id] = connection;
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
            else if (!existing.Matches(migration.Value))
            {
                throw new InvalidDataException("The repository-local registration conflicts with legacy Workspace history.");
            }
        }

        foreach (var migration in pending)
        {
            await RepositoryLocalProjectStore.WriteAsync(migration.Key, migration.Value, cancellationToken).ConfigureAwait(false);
        }

        return [.. legacyConnections.Values,];
    }

    private static void Validate(string root, WorkspaceManifest manifest)
    {
        if (manifest.SchemaVersion is not (1 or 2) || manifest.WorkspaceId == Guid.Empty || manifest.Projects is null
            || (manifest.SchemaVersion == 1) != (manifest.Connections is not null))
        {
            throw new InvalidDataException("Unsupported or malformed Workspace data.");
        }

        var connections = new Dictionary<Guid, ProviderConnection>();
        foreach (var connection in manifest.Connections ?? [])
        {
            if (connection is null || connection.Id == Guid.Empty || !connections.TryAdd(connection.Id, connection)
                || connection.AccountId <= 0
                || !ProviderEndpoints.IsValidApiBaseUri(connection.Provider, connection.ApiBaseUri)
                || string.IsNullOrWhiteSpace(connection.LastKnownLogin))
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
                || !ProviderEndpoints.IsValidApiBaseUri(project.Identity.Provider, project.Identity.ApiBaseUri)
                || project.Identity.RepositoryId <= 0
                || project.ConnectionId == Guid.Empty
                || (manifest.SchemaVersion == 1 && (!connections.TryGetValue(project.ConnectionId, out var connection)
                    || connection.Provider != project.Identity.Provider || connection.ApiBaseUri != project.Identity.ApiBaseUri))
                || (manifest.SchemaVersion == 2 && project.ConnectionAccountId is not > 0)
                || project.LastKnownOwnerId <= 0 || project.IssueSyncIntervalSeconds <= 0
                || string.IsNullOrWhiteSpace(project.LastKnownFullName) || string.IsNullOrWhiteSpace(project.LastKnownDefaultBranch)
                || string.IsNullOrWhiteSpace(project.RemoteName)
                || !paths.Add(WorkspacePaths.Resolve(root, project.CheckoutPath)))
            {
                throw new InvalidDataException("Invalid or duplicate project registration.");
            }
        }
    }
}