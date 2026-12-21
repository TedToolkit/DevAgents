// -----------------------------------------------------------------------
// <copyright file="RepositoryLocalProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Projects;
using TedToolkit.DevAgents.Application.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Workspaces;

internal static class RepositoryLocalProjectStore
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false), },
    };

    internal static async Task<ProjectRegistration?> ReadAsync(string checkout, string relative, CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is null || configuration.Removed == true || configuration.RelinkSource is not null)
        {
            return null;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        var snapshot = await ReadAsync<RepositorySnapshot>(SnapshotPath(checkout), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("The repository's DevAgents metadata snapshot is missing.");
        if (snapshot.Identity != configuration.Identity || snapshot.OwnerId <= 0 || string.IsNullOrWhiteSpace(snapshot.FullName)
            || string.IsNullOrWhiteSpace(snapshot.DefaultBranch))
        {
            throw new InvalidDataException("The repository's DevAgents metadata snapshot is invalid.");
        }

        return new(configuration.Identity, configuration.ConnectionId, snapshot.OwnerId, snapshot.FullName, snapshot.DefaultBranch,
            relative, configuration.RemoteName ?? "origin", configuration.TargetBranchOverride,
            configuration.Intake ?? IssueIntakeRule.Default,
            configuration.IssueSyncIntervalSeconds ?? 60)
        {
            ProjectStateId = configuration.ProjectStateId,
            ExpectedAccountId = configuration.ExpectedAccountId,
        };
    }

    internal static Task<ProjectConfiguration?> ReadConfigurationAsync(string checkout, in CancellationToken cancellationToken)
    {
        return ReadValidatedConfigurationAsync(Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), "project.json"), cancellationToken);
    }

    internal static async Task RequireActiveProjectAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is { Removed: not true, RelinkSource: null, RelinkDestination: null, }
            && configuration.ProjectStateId == projectStateId && configuration.Identity == project)
        {
            return;
        }

        throw new InvalidOperationException("The checkout no longer owns this active DevAgents Project. Reopen the Project.");
    }

    internal static async Task PrepareAsync(string checkout, ProjectRegistration project, CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is not null && (configuration.Identity != project.Identity
            || configuration.ProjectStateId != project.ProjectStateId))
        {
            throw new InvalidOperationException("The checkout belongs to a different DevAgents project.");
        }

        var directory = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        ProjectStoragePaths.RequireOrdinaryFile(Path.Combine(directory, "project.json"));
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"));
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "tasks"));
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "worktrees"));
        var snapshot = await ReadAsync<RepositorySnapshot>(SnapshotPath(checkout), cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.Identity == project.Identity)
        {
            return;
        }

        throw new InvalidOperationException("The managed directory contains metadata for a different Git repository.");
    }

    internal static async Task WriteAsync(string checkout, ProjectRegistration project, CancellationToken cancellationToken)
    {
        await WriteRegistrationAsync(checkout, project, null, null, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WriteRegistrationAsync(string checkout, ProjectRegistration project, bool? removed, string? relinkSource,
        CancellationToken cancellationToken)
    {
        await PrepareAsync(checkout, project, cancellationToken).ConfigureAwait(false);
        var directory = ProjectStoragePaths.DirectoryFor(checkout);
        var snapshot = new RepositorySnapshot(project.Identity, project.LastKnownOwnerId, project.LastKnownFullName,
            project.LastKnownDefaultBranch);
        await WriteAsync(SnapshotPath(checkout), snapshot, cancellationToken).ConfigureAwait(false);
        var replacement = new ProjectConfiguration(1, project.ProjectStateId, project.Identity, project.ConnectionId,
            project.ExpectedAccountId,
            project.RemoteName == "origin" ? null : project.RemoteName, project.TargetBranchOverride,
            IsDefaultIntake(project.Intake) ? null : project.Intake,
            project.IssueSyncIntervalSeconds == 60 ? null : project.IssueSyncIntervalSeconds,
            removed, relinkSource, null);
        await WriteAsync(Path.Combine(directory, "project.json"), replacement, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task RelinkAsync(string source, string destination, ProjectRegistration project,
        CancellationToken cancellationToken)
    {
        var sourcePath = VerifiedRelinkPath(source, destination);
        var destinationPath = VerifiedRelinkPath(destination, source);
        var original = await ReadConfigurationAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        var current = await ReadConfigurationAsync(destinationPath, cancellationToken).ConfigureAwait(false);
        if (original is null || original.Identity != project.Identity || original.ProjectStateId != project.ProjectStateId
            || original.RelinkSource is not null
            || (original.Removed == true && original.RelinkDestination != destinationPath)
            || (current is not null && (current.Identity != project.Identity || current.ProjectStateId != project.ProjectStateId
                || (current.RelinkSource is not null && current.RelinkSource != sourcePath))))
        {
            throw new InvalidDataException("The authorized relink has conflicting history. Both directories are preserved.");
        }

        if (original.Removed == true && current is { Removed: not true, RelinkSource: null, })
        {
            return;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(destinationPath, cancellationToken).ConfigureAwait(false);
        if (current?.RelinkSource != sourcePath || current.Removed != true)
        {
            await WriteRegistrationAsync(destinationPath, project, true, sourcePath, cancellationToken).ConfigureAwait(false);
            current = await ReadConfigurationAsync(destinationPath, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The authorized relink lost its pending configuration.");
        }

        await using var sourceChat = AcquireStateClaim(sourcePath, "conversations", "project.json").ConfigureAwait(false);
        await using var sourceTasks = AcquireStateClaim(sourcePath, "tasks", "state.json").ConfigureAwait(false);
        await using var sourceIssues = AcquireStateClaim(sourcePath, "issues", "state.json").ConfigureAwait(false);
        await using var destinationChat = AcquireStateClaim(destinationPath, "conversations", "project.json").ConfigureAwait(false);
        await using var destinationTasks = AcquireStateClaim(destinationPath, "tasks", "state.json").ConfigureAwait(false);
        await using var destinationIssues = AcquireStateClaim(destinationPath, "issues", "state.json").ConfigureAwait(false);
        await CopyHistoryForRelinkAsync(sourcePath, destinationPath, cancellationToken).ConfigureAwait(false);
        await WriteAsync(ConfigurationPath(sourcePath), original with { Removed = true, RelinkDestination = destinationPath, },
            cancellationToken).ConfigureAwait(false);
        await WriteAsync(ConfigurationPath(destinationPath), current with { Removed = null, RelinkSource = null, },
            cancellationToken).ConfigureAwait(false);
    }

    private static string VerifiedRelinkPath(string path, string checkout)
    {
        if (Path.IsPathFullyQualified(path) && WorkspacePaths.Resolve(path, ".") == path && Path.GetRelativePath(checkout, path) != ".")
        {
            return path;
        }

        throw new InvalidDataException("An interrupted project relink references an invalid checkout.");
    }

    internal static async Task RemoveAsync(string checkout, CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            return;
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await WriteAsync(Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), "project.json"),
            configuration with { Removed = true, }, cancellationToken).ConfigureAwait(false);
    }

    internal static void RequireRelinkIdle(string source)
    {
        foreach (var name in new[] { "worktrees", "runs", })
        {
            var directory = ProjectStoragePaths.SubdirectoryFor(source, name);
            if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            {
                throw new InvalidOperationException("Resolve the previous checkout's managed execution artifacts before relinking.");
            }
        }

        var conversations = ProjectStoragePaths.SubdirectoryFor(source, "conversations");
        if (!Directory.Exists(conversations) || !Directory.EnumerateFileSystemEntries(conversations).Any(path =>
                Path.GetFileName(path) is not ("project.json" or "project.json.lock")))
        {
            return;
        }

        throw new InvalidOperationException("Resolve the previous checkout's unmanaged conversation artifacts before relinking.");
    }

    private static FileStream AcquireStateClaim(string checkout, string directoryName, string fileName)
    {
        var directory = ProjectStoragePaths.SubdirectoryFor(checkout, directoryName);
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName + ".lock");
        ProjectStoragePaths.RequireOrdinaryFile(path);
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static async Task CopyHistoryForRelinkAsync(string source, string destination, CancellationToken cancellationToken)
    {
        RequireRelinkIdle(source);
        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "tasks"), "state.json"),
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "tasks"), "state.json"), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "tasks"), "state.json.v2"),
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "tasks"), "state.json.v2"), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "issues"), "state.json"),
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "issues"), "state.json"), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "conversations"), "project.json"),
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "conversations"), "project.json"), cancellationToken)
            .ConfigureAwait(false);

        var destinationObservation = Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "issues"), "observation.json");
        if (File.Exists(destinationObservation))
        {
            return;
        }

        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "issues"), "observation.json"),
            destinationObservation, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<bool> CanAbandonRelinkAsync(string source, string destination, ProjectRegistration project,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(source))
        {
            return false;
        }

        var original = await ReadConfigurationAsync(source, cancellationToken).ConfigureAwait(false);
        if (original is null || original.Removed == true || original.RelinkSource is not null
            || original.Identity != project.Identity || original.ProjectStateId != project.ProjectStateId)
        {
            return false;
        }

        var pending = Directory.Exists(destination)
            ? await ReadConfigurationAsync(destination, cancellationToken).ConfigureAwait(false) : null;
        return pending is null || (pending.Removed == true && pending.RelinkSource == source
            && pending.Identity == project.Identity && pending.ProjectStateId == project.ProjectStateId);
    }

    private static async Task CopyFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(source);
        ProjectStoragePaths.RequireOrdinaryFile(destination);
        if (!File.Exists(source))
        {
            return;
        }

        var bytes = await File.ReadAllBytesAsync(source, cancellationToken).ConfigureAwait(false);
        if (File.Exists(destination))
        {
            var existing = await File.ReadAllBytesAsync(destination, cancellationToken).ConfigureAwait(false);
            if (!existing.AsSpan().SequenceEqual(bytes))
            {
                throw new InvalidDataException("The destination checkout contains different DevAgents history. Both copies are preserved.");
            }

            return;
        }

        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static async Task<T?> ReadAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        try
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            await using var lifetime = stream.ConfigureAwait(false);
            return await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("DevAgents project data is empty.");
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal static async Task WriteAsync<T>(string path, T data, CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, data, Json, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static async Task<ProjectConfiguration?> ReadValidatedConfigurationAsync(string path, CancellationToken cancellationToken)
    {
        var configuration = await ReadAsync<ProjectConfiguration>(path, cancellationToken).ConfigureAwait(false);
        if (configuration is not null && (configuration.SchemaVersion != 1 || configuration.ProjectStateId == Guid.Empty
            || configuration.Identity is null || configuration.Identity.RepositoryId <= 0
            || !ProviderEndpoints.IsValidApiBaseUri(configuration.Identity.Provider, configuration.Identity.ApiBaseUri)
            || configuration.ConnectionId == Guid.Empty
            || configuration.ExpectedAccountId is <= 0
            || configuration.IssueSyncIntervalSeconds is <= 0))
        {
            throw new InvalidDataException("Unsupported or invalid repository-local project configuration.");
        }

        return configuration;
    }

    private static string SnapshotPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"), "repository.json");
    }

    private static string ConfigurationPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), "project.json");
    }

    private static bool IsDefaultIntake(IssueIntakeRule intake)
    {
        return intake.AssigneeMode == AssigneeMode.ConnectedAccount && intake.AssigneeId is null
            && intake.RequiredLabelIds.Count == 0 && intake.MilestoneId is null;
    }

    internal sealed record ProjectConfiguration(int SchemaVersion, Guid ProjectStateId, RepositoryIdentity Identity, Guid ConnectionId,
        long? ExpectedAccountId, string? RemoteName, string? TargetBranchOverride, IssueIntakeRule? Intake, int? IssueSyncIntervalSeconds,
        bool? Removed, string? RelinkSource, string? RelinkDestination);

    private sealed record RepositorySnapshot(RepositoryIdentity Identity, long OwnerId, string FullName, string DefaultBranch);
}