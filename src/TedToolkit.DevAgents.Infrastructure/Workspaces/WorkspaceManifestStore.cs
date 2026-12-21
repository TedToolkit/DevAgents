// -----------------------------------------------------------------------
// <copyright file="WorkspaceManifestStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

[Singleton<IWorkspaceManifestStore>]
public sealed class WorkspaceManifestStore : IWorkspaceManifestStore
{
    private const string FILE_NAME = "devagents.workspace.json";

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false), },
    };

    public async Task<IAsyncDisposable> ClaimAsync(string root, CancellationToken cancellationToken)
    {
        var directory = await GitCheckoutInspector.WorkspaceMetadataDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        var lockPath = Path.Combine(directory, FILE_NAME + ".lock");
        EnsureOrdinaryFile(lockPath);
        return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public async Task<WorkspaceDocument?> ReadAsync(string root, CancellationToken cancellationToken)
    {
        var directory = await GitCheckoutInspector.WorkspaceMetadataDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        return await ReadDocumentAsync(root, Path.Combine(directory, FILE_NAME), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<WorkspaceDocument?> ReadDocumentAsync(string root, string path, CancellationToken cancellationToken)
    {
        EnsureOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize<WorkspaceManifest>(bytes, _json) ?? throw new InvalidDataException("Workspace is empty.");
        Validate(root, manifest);
        return new(manifest, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public async Task<WorkspaceDocument> WriteAsync(string root, WorkspaceManifest manifest, string? expectedRevision,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Validate(root, manifest);
        var directory = await GitCheckoutInspector.WorkspaceMetadataDirectoryAsync(root, cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(directory, FILE_NAME);
        var lockPath = path + ".lock";
        EnsureOrdinaryFile(path);
        EnsureOrdinaryFile(lockPath);
        var claim = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        await using var claimLifetime = claim.ConfigureAwait(false);
        var current = await ReadDocumentAsync(root, path, cancellationToken).ConfigureAwait(false);
        if (current?.Revision != expectedRevision)
        {
            throw new InvalidOperationException("The workspace changed. Reopen it before making changes.");
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, _json);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }

        return new(manifest, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static void EnsureOrdinaryFile(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is null && !Directory.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("Workspace manifest and lock must be ordinary files.");
    }

    private static void Validate(string root, WorkspaceManifest manifest)
    {
        if (manifest.SchemaVersion is not (1 or 2) || manifest.WorkspaceId == Guid.Empty || manifest.Projects is null
            || (manifest.SchemaVersion == 1) != (manifest.Connections is not null))
        {
            throw new InvalidDataException("Unsupported or malformed workspace manifest.");
        }

        var connections = new Dictionary<Guid, ProviderConnection>();
        foreach (var connection in manifest.Connections ?? [])
        {
            if (connection is null || connection.Id == Guid.Empty || !connections.TryAdd(connection.Id, connection)
                || connection.AccountId <= 0
                || !ProviderEndpoints.IsValidApiBaseUri(connection.Provider, connection.ApiBaseUri)
                || string.IsNullOrWhiteSpace(connection.LastKnownLogin))
            {
                throw new InvalidDataException("Invalid or duplicate connection.");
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
}