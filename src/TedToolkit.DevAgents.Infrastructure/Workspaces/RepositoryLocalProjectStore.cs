// -----------------------------------------------------------------------
// <copyright file="RepositoryLocalProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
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
        if (configuration is null || configuration.Removed == true)
        {
            return null;
        }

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

    internal static async Task WriteAsync(string checkout, ProjectRegistration project, CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is not null && (configuration.Identity != project.Identity
            || configuration.ProjectStateId != project.ProjectStateId))
        {
            throw new InvalidOperationException("The checkout belongs to a different DevAgents project.");
        }

        var directory = await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "issues"));
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "tasks"));
        Directory.CreateDirectory(ProjectStoragePaths.SubdirectoryFor(checkout, "worktrees"));
        var snapshot = new RepositorySnapshot(project.Identity, project.LastKnownOwnerId, project.LastKnownFullName,
            project.LastKnownDefaultBranch);
        await WriteAsync(SnapshotPath(checkout), snapshot, cancellationToken).ConfigureAwait(false);
        var replacement = new ProjectConfiguration(1, project.ProjectStateId, project.Identity, project.ConnectionId,
            project.ExpectedAccountId,
            project.RemoteName == "origin" ? null : project.RemoteName, project.TargetBranchOverride,
            IsDefaultIntake(project.Intake) ? null : project.Intake,
            project.IssueSyncIntervalSeconds == 60 ? null : project.IssueSyncIntervalSeconds,
            null);
        await WriteAsync(Path.Combine(directory, "project.json"), replacement, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task RemoveAsync(string checkout, CancellationToken cancellationToken)
    {
        var configuration = await ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is null)
        {
            return;
        }

        await WriteAsync(Path.Combine(ProjectStoragePaths.DirectoryFor(checkout), "project.json"),
            configuration with { Removed = true, }, cancellationToken).ConfigureAwait(false);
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
            || configuration.Identity.ApiBaseUri is not { IsAbsoluteUri: true, }
            || !Enum.IsDefined(configuration.Identity.Provider) || configuration.ConnectionId == Guid.Empty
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

    private static bool IsDefaultIntake(IssueIntakeRule intake)
    {
        return intake.AssigneeMode == AssigneeMode.ConnectedAccount && intake.AssigneeId is null
            && intake.RequiredLabelIds.Count == 0 && intake.MilestoneId is null;
    }

    internal sealed record ProjectConfiguration(int SchemaVersion, Guid ProjectStateId, RepositoryIdentity Identity, Guid ConnectionId,
        long? ExpectedAccountId, string? RemoteName, string? TargetBranchOverride, IssueIntakeRule? Intake, int? IssueSyncIntervalSeconds,
        bool? Removed);

    private sealed record RepositorySnapshot(RepositoryIdentity Identity, long OwnerId, string FullName, string DefaultBranch);
}