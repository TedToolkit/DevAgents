// -----------------------------------------------------------------------
// <copyright file="RepositoryLocalProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Persistence;

namespace DevAgents.Infrastructure.Workspaces;

internal static class RepositoryLocalProjectStore
{
    private static readonly FileStatCache<ProjectConfiguration> _configurationCache = new();

    private static readonly FileStatCache<RepositorySnapshot> _snapshotCache = new();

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
        var registration = await ReadPreviewAsync(checkout, relative, cancellationToken).ConfigureAwait(false);
        if (registration is not null)
        {
            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        }

        return registration;
    }

    internal static async Task<ProjectRegistration?> ReadPreviewAsync(string checkout, string relative, CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration?.IsActive() != true)
        {
            return null;
        }

        var snapshotPath = SnapshotPath(checkout);
        ProjectStoragePaths.RequireOrdinaryFile(snapshotPath);
        if (!_snapshotCache.TryGet(snapshotPath, out var snapshot))
        {
            snapshot = await ReadAsync<RepositorySnapshot>(snapshotPath, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidDataException("The repository's DevAgents metadata snapshot is missing.");
            if (snapshot.Identity != configuration.Identity || snapshot.OwnerId <= 0 || string.IsNullOrWhiteSpace(snapshot.FullName)
                || string.IsNullOrWhiteSpace(snapshot.DefaultBranch))
            {
                throw new InvalidDataException("The repository's DevAgents metadata snapshot is invalid.");
            }

            _snapshotCache.Set(snapshotPath, snapshot);
        }
        else if (snapshot.Identity != configuration.Identity || snapshot.OwnerId <= 0 || string.IsNullOrWhiteSpace(snapshot.FullName)
            || string.IsNullOrWhiteSpace(snapshot.DefaultBranch))
        {
            throw new InvalidDataException("The repository's DevAgents metadata snapshot is invalid.");
        }

        return new(configuration.Identity, configuration.ConnectionId, snapshot.OwnerId, snapshot.FullName, snapshot.DefaultBranch,
            relative, configuration.RemoteName ?? "origin", null,
            IssueIntakeRule.Default,
            configuration.IssueSyncIntervalSeconds ?? ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS)
        {
            ProjectStateId = configuration.ProjectStateId,
            ConnectionAccountId = configuration.ExpectedAccountId,
        };
    }

    internal static async Task<bool> MatchesProjectBindingAsync(string checkout, ProjectRegistration project,
        CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        return configuration?.IsActive() == true && configuration.Matches(project)
            && configuration.ConnectionId == project.ConnectionId && configuration.ExpectedAccountId == project.ConnectionAccountId;
    }

    internal static async Task<ProjectConfiguration?> ReadConfigurationAsync(string checkout, CancellationToken cancellationToken)
    {
        var path = ConfigurationPath(checkout);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (_configurationCache.TryGet(path, out var cached))
        {
            return cached;
        }

        var configuration = await ReadAsync<ProjectConfiguration>(path, cancellationToken).ConfigureAwait(false);
        if (configuration is not null && (configuration.SchemaVersion != 1 || configuration.ProjectStateId == Guid.Empty
            || configuration.Identity is null || configuration.Identity.RepositoryId <= 0
            || !ProviderEndpoints.IsValidApiBaseUri(configuration.Identity.Provider, configuration.Identity.ApiBaseUri)
            || configuration.ConnectionId == Guid.Empty
            || configuration.ExpectedAccountId is not > 0
            || configuration.IssueSyncIntervalSeconds is <= 0))
        {
            throw new InvalidDataException("Unsupported or invalid repository-local project configuration.");
        }

        if (configuration is not null)
        {
            _configurationCache.Set(path, configuration);
        }

        return configuration;
    }

    internal static async Task RequireActiveStorageAsync(string checkout, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken).ConfigureAwait(false);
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
        if (configuration?.Matches(project) == false)
        {
            throw new InvalidOperationException("The checkout belongs to a different DevAgents project.");
        }

        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        foreach (var name in new[] { "issues", "tasks", "conversations", "worktrees", })
        {
            Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, name));
        }

        var snapshot = await ReadAsync<RepositorySnapshot>(SnapshotPath(checkout), cancellationToken).ConfigureAwait(false);
        if (snapshot is null || snapshot.Identity == project.Identity)
        {
            return;
        }

        throw new InvalidOperationException("The managed directory contains metadata for a different Git repository.");
    }

    internal static Task WriteAsync(string checkout, ProjectRegistration project, in CancellationToken cancellationToken)
    {
        return WriteRegistrationAsync(checkout, project, null, cancellationToken);
    }

    private static async Task<ProjectConfiguration> WriteRegistrationAsync(string checkout, ProjectRegistration project,
        string? relinkSource, CancellationToken cancellationToken)
    {
        await PrepareAsync(checkout, project, cancellationToken).ConfigureAwait(false);
        var snapshot = new RepositorySnapshot(project.Identity, project.LastKnownOwnerId, project.LastKnownFullName,
            project.LastKnownDefaultBranch);
        await WriteAsync(SnapshotPath(checkout), snapshot, cancellationToken).ConfigureAwait(false);
        var replacement = new ProjectConfiguration(1, project.ProjectStateId, project.Identity, project.ConnectionId,
            project.ConnectionAccountId,
            project.RemoteName == "origin" ? null : project.RemoteName, null,
            null,
            project.IssueSyncIntervalSeconds == ProjectRegistration.DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS
                ? null : project.IssueSyncIntervalSeconds,
            relinkSource is null ? null : true, relinkSource, null);
        await WriteAsync(ConfigurationPath(checkout), replacement, cancellationToken).ConfigureAwait(false);
        return replacement;
    }

    internal static async Task RelinkAsync(string source, string destination, ProjectRegistration project,
        CancellationToken cancellationToken)
    {
        var sourcePath = VerifiedRelinkPath(source, destination);
        var destinationPath = VerifiedRelinkPath(destination, source);
        var original = await ReadConfigurationAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        var current = await ReadConfigurationAsync(destinationPath, cancellationToken).ConfigureAwait(false);
        if (original?.Matches(project) != true || original.RelinkSource is not null
            || (original.Removed == true && original.RelinkDestination != destinationPath)
            || (current is not null && (!current.Matches(project)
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
        await ProjectStoragePaths.InitializeAsync(sourcePath, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(destinationPath, cancellationToken).ConfigureAwait(false);
        RequireRelinkIdle(sourcePath);
        await using var sourceChat = ClaimHistory(ProjectStoragePaths.ConversationStateFile(sourcePath)).ConfigureAwait(false);
        await using var sourceTasks = ClaimHistory(ProjectStoragePaths.TaskStateFile(sourcePath)).ConfigureAwait(false);
        await using var sourcePreviews = ClaimHistory(ProjectStoragePaths.TaskPreviewFile(sourcePath)).ConfigureAwait(false);
        await using var sourceIssues = ClaimHistory(Path.Combine(ProjectStoragePaths.SubdirectoryFor(sourcePath, "issues"), "state.json"))
            .ConfigureAwait(false);
        await using var destinationChat = ClaimHistory(ProjectStoragePaths.ConversationStateFile(destinationPath)).ConfigureAwait(false);
        await using var destinationTasks = ClaimHistory(ProjectStoragePaths.TaskStateFile(destinationPath)).ConfigureAwait(false);
        await using var destinationPreviews = ClaimHistory(ProjectStoragePaths.TaskPreviewFile(destinationPath)).ConfigureAwait(false);
        await using var destinationIssues = ClaimHistory(
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destinationPath, "issues"), "state.json")).ConfigureAwait(false);
        if (current?.RelinkSource != sourcePath || current.Removed != true)
        {
            current = await WriteRegistrationAsync(destinationPath, project, sourcePath, cancellationToken).ConfigureAwait(false);
        }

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
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        await WriteAsync(ConfigurationPath(checkout),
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
                Path.GetFileName(path) is not ("state.json" or "state.json.lock" or "project.json" or "project.json.lock")))
        {
            return;
        }

        throw new InvalidOperationException("Resolve the previous checkout's unmanaged conversation artifacts before relinking.");
    }

    private static async Task CopyHistoryForRelinkAsync(string source, string destination, CancellationToken cancellationToken)
    {
        RequireRelinkIdle(source);
        await CopyFileAsync(ProjectStoragePaths.TaskIndexFile(source), ProjectStoragePaths.TaskIndexFile(destination),
            cancellationToken).ConfigureAwait(false);
        await CopyDirectoryFilesAsync(ProjectStoragePaths.TaskItemsDirectory(source),
            ProjectStoragePaths.TaskItemsDirectory(destination), cancellationToken).ConfigureAwait(false);
        await CopyDirectoryFilesAsync(ProjectStoragePaths.TaskPreparationsDirectory(source),
            ProjectStoragePaths.TaskPreparationsDirectory(destination), cancellationToken).ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.TaskStateFile(source), ProjectStoragePaths.TaskStateFile(destination), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.TaskPreviewFile(source), ProjectStoragePaths.TaskPreviewFile(destination),
            cancellationToken).ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.TaskStateFile(source) + ".v2", ProjectStoragePaths.TaskStateFile(destination) + ".v2",
            cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.TaskStateFile(source) + ".v3", ProjectStoragePaths.TaskStateFile(destination) + ".v3",
            cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.IssueIndexFile(source), ProjectStoragePaths.IssueIndexFile(destination),
            cancellationToken).ConfigureAwait(false);
        await CopyDirectoryFilesAsync(ProjectStoragePaths.IssueItemsDirectory(source),
            ProjectStoragePaths.IssueItemsDirectory(destination), cancellationToken).ConfigureAwait(false);
        await CopyDirectoryFilesAsync(ProjectStoragePaths.IssueReviewsDirectory(source),
            ProjectStoragePaths.IssueReviewsDirectory(destination), cancellationToken).ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.IssueLegacyStateFile(source),
            ProjectStoragePaths.IssueLegacyStateFile(destination), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.IssueLegacyStateFile(source) + ".v1",
            ProjectStoragePaths.IssueLegacyStateFile(destination) + ".v1", cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(Path.Combine(ProjectStoragePaths.SubdirectoryFor(source, "conversations"), "project.json"),
            Path.Combine(ProjectStoragePaths.SubdirectoryFor(destination, "conversations"), "project.json"), cancellationToken)
            .ConfigureAwait(false);
        await CopyFileAsync(ProjectStoragePaths.ConversationStateFile(source),
            ProjectStoragePaths.ConversationStateFile(destination), cancellationToken).ConfigureAwait(false);

        var destinationObservation = ProjectStoragePaths.IssueObservationFile(destination);
        if (File.Exists(destinationObservation))
        {
            return;
        }

        await CopyFileAsync(ProjectStoragePaths.IssueObservationFile(source),
            destinationObservation, cancellationToken).ConfigureAwait(false);
    }

    private static FileStream ClaimHistory(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        return new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal static async Task<bool> CanAbandonRelinkAsync(string source, string destination, ProjectRegistration project,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(source))
        {
            return false;
        }

        var original = await ReadConfigurationAsync(source, cancellationToken).ConfigureAwait(false);
        if (original?.IsActive() != true || !original.Matches(project))
        {
            return false;
        }

        var pending = Directory.Exists(destination)
            ? await ReadConfigurationAsync(destination, cancellationToken).ConfigureAwait(false) : null;
        return pending is null || (pending.Removed == true && pending.RelinkSource == source && pending.Matches(project));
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

        await ProjectStoragePaths.WriteAtomicAsync(destination, bytes, false, cancellationToken).ConfigureAwait(false);
    }

    private static async Task CopyDirectoryFilesAsync(string sourceDirectory, string destinationDirectory,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryDirectory(sourceDirectory);
        ProjectStoragePaths.RequireOrdinaryDirectory(destinationDirectory);
        if (!Directory.Exists(sourceDirectory))
        {
            return;
        }

        Directory.CreateDirectory(destinationDirectory);
        foreach (var file in Directory.EnumerateFiles(sourceDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            var destination = Path.Combine(destinationDirectory, Path.GetFileName(file));
            await CopyFileAsync(file, destination, cancellationToken).ConfigureAwait(false);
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
        _configurationCache.Invalidate(path);
        _snapshotCache.Invalidate(path);
        await ProjectStoragePaths.WriteAtomicAsync(path, (stream, token) => JsonSerializer.SerializeAsync(stream, data, Json, token),
            true, cancellationToken).ConfigureAwait(false);
        _configurationCache.Invalidate(path);
        _snapshotCache.Invalidate(path);
    }

    private static string SnapshotPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"), "repository.json");
    }

    private static string ConfigurationPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), "project.json");
    }

    internal sealed record ProjectConfiguration(int SchemaVersion, Guid ProjectStateId, RepositoryIdentity Identity, Guid ConnectionId,
        long? ExpectedAccountId, string? RemoteName, string? TargetBranchOverride, IssueIntakeRule? Intake, int? IssueSyncIntervalSeconds,
        bool? Removed, string? RelinkSource, string? RelinkDestination)
    {
        internal bool IsActive()
        {
            return Removed != true && RelinkSource is null && RelinkDestination is null;
        }

        internal bool Matches(ProjectRegistration project)
        {
            return Identity == project.Identity && ProjectStateId == project.ProjectStateId;
        }
    }

    private sealed record RepositorySnapshot(RepositoryIdentity Identity, long OwnerId, string FullName, string DefaultBranch);
}