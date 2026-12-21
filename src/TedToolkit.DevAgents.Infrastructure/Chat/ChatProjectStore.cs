// -----------------------------------------------------------------------
// <copyright file="ChatProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application.Chat;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Workspaces;
using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents.Infrastructure.Chat;

[Singleton<IChatProjectStore>]
public sealed class ChatProjectStore : IChatProjectStore
{
    private readonly string _root;

    public ChatProjectStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "chat"))
    {
    }

    internal ChatProjectStore(string root)
    {
        _root = Path.GetFullPath(root);
    }

    public async Task<ChatProjectData> ReadAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await RequireProjectAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var path = ProjectStoragePaths.ConversationStateFile(checkout);
        if (!File.Exists(path) && File.Exists(LegacyPathFor(projectStateId, project)))
        {
            var migration = await ClaimAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
            await migration.DisposeAsync().ConfigureAwait(false);
        }

        var data = await ReadDocumentAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
        await RequireRegistrationAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        return data;
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned claim owns the stream; the failure path disposes it.")]
    public async Task<IChatProjectClaim> ClaimAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        await RequireProjectAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var path = ProjectStoragePaths.ConversationStateFile(checkout);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        try
        {
            await RequireProjectAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
            var legacy = LegacyPathFor(projectStateId, project);
            if (!File.Exists(path) && File.Exists(legacy))
            {
                await MigrateAsync(legacy, path, projectStateId, project, cancellationToken).ConfigureAwait(false);
            }

            var data = await ReadDocumentAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
            return new ProjectClaim(path, claim, data, checkout);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned publication claim owns the stream; the failure path disposes it.")]
    public async Task<IAsyncDisposable> ClaimPublicationAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        await RequireProjectAsync(projectStateId, project, checkout, cancellationToken).ConfigureAwait(false);
        var path = Path.Combine(_root, "publication", ProjectKey(project));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        ProjectStoragePaths.RequireOrdinaryFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        try
        {
            var locations = await ReadLocationsAsync(project, cancellationToken).ConfigureAwait(false);
            checkout = WorkspacePaths.Resolve(checkout, ".");
            if (locations.TryGetValue(projectStateId, out var previous) && Path.GetRelativePath(previous, checkout) != ".")
            {
                await VerifyPublicationRelinkAsync(projectStateId, project, previous, checkout, cancellationToken).ConfigureAwait(false);
            }

            locations[projectStateId] = checkout;
            await WriteLocationsAsync(project, locations, cancellationToken).ConfigureAwait(false);
            return new PublicationClaim(this, claim, projectStateId, project, locations);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task VerifyPublicationRelinkAsync(Guid projectStateId, RepositoryIdentity project, string previous, string checkout,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(previous))
        {
            throw new PublicationHistoryException();
        }

        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(previous, cancellationToken).ConfigureAwait(false);
        var registration = await RepositoryLocalProjectStore.ReadConfigurationAsync(previous, cancellationToken).ConfigureAwait(false);
        if (registration is not { Removed: true, RelinkSource: null, RelinkDestination: not null, }
            || registration.ProjectStateId != projectStateId || registration.Identity != project)
        {
            throw new PublicationHistoryException("An earlier checkout owns this project's publication history. Reconcile it there first.");
        }

        var previousPath = ProjectStoragePaths.ConversationStateFile(previous);
        if (!File.Exists(previousPath))
        {
            throw new PublicationHistoryException("A prior publication's conversation state is unavailable. Restore the owning checkout.");
        }

        var prior = await ReadDocumentAsync(previousPath, projectStateId, project, cancellationToken).ConfigureAwait(false);
        var legacy = await ReadDocumentAsync(LegacyPathFor(projectStateId, project), projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var current = await ReadDocumentAsync(ProjectStoragePaths.ConversationStateFile(checkout), projectStateId, project,
            cancellationToken).ConfigureAwait(false);
        if (prior.Proposals.Concat(legacy.Proposals).Where(IsUnresolved).All(item => current.Proposals.Any(next =>
            next.OperationMarker == item.OperationMarker && next.PayloadDigest == item.PayloadDigest
            && next.ContextDigest == item.ContextDigest && next.ApprovedAt == item.ApprovedAt
            && (next.Decision.State == ChatDecisionState.Reconcile
                || (next.Decision is { State: ChatDecisionState.Completed, Issue: { } issue, }
                    && issue.Title == item.IssueTitle && issue.Body == item.IssueBody)))))
        {
            return;
        }

        throw new PublicationHistoryException(
            "The replacement checkout is missing unresolved publication history. Restore the owning checkout.");
    }

    public async Task<ChatDecision?> FindUnresolvedPublicationAsync(RepositoryIdentity project, string goalMarker, string title,
        string currentOperation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var locations = await ReadLocationsAsync(project, cancellationToken).ConfigureAwait(false);
        foreach (var (projectStateId, checkout) in locations)
        {
            if (!Directory.Exists(checkout))
            {
                throw new PublicationHistoryException();
            }

            await RequireProjectAsync(projectStateId, project, checkout, cancellationToken, allowRetired: true).ConfigureAwait(false);
            var path = ProjectStoragePaths.ConversationStateFile(checkout);
            if (!File.Exists(path))
            {
                throw new PublicationHistoryException(
                    "A prior publication's conversation state is unavailable. Restore the owning checkout.");
            }

            var data = await ReadDocumentAsync(path, projectStateId, project, cancellationToken).ConfigureAwait(false);
            var unresolved = FindUnresolved(data, goalMarker, title, currentOperation);
            if (unresolved is not null)
            {
                return unresolved;
            }
        }

        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var projectStateId)
                || locations.ContainsKey(projectStateId))
            {
                continue;
            }

            var data = await ReadDocumentAsync(LegacyPathFor(projectStateId, project), projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            var unresolved = FindUnresolved(data, goalMarker, title, currentOperation);
            if (unresolved is not null)
            {
                return unresolved;
            }
        }

        return null;
    }

    private static ChatDecision? FindUnresolved(ChatProjectData data, string goalMarker, string title, string currentOperation)
    {
        return data.Proposals.FirstOrDefault(item => IsUnresolved(item) && item.OperationMarker != currentOperation
            && (item.IssueBody?.Contains(goalMarker, StringComparison.Ordinal) == true
                || string.Equals(item.IssueTitle, title, StringComparison.OrdinalIgnoreCase)))?.Decision;
    }

    private static bool IsUnresolved(ChatProposal item)
    {
        return item.Decision.State == ChatDecisionState.Reconcile && item.Decision.Kind == ChatDecisionKind.PublishIssue;
    }

    private async Task<Dictionary<Guid, string>> ReadLocationsAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var path = LocationsPath(project);
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return [];
        }

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        var locations = JsonSerializer.Deserialize(bytes, ChatProjectJsonContext.Default.PublicationLocations);
        if (locations?.Any(item => item.Key == Guid.Empty || !Path.IsPathFullyQualified(item.Value)) != false)
        {
            throw new InvalidDataException("The native publication locations are invalid.");
        }

        return locations;
    }

    private Task WriteLocationsAsync(RepositoryIdentity project, Dictionary<Guid, string> locations, in CancellationToken cancellationToken)
    {
        return ProjectStoragePaths.WriteAtomicAsync(LocationsPath(project),
            (stream, token) => JsonSerializer.SerializeAsync(stream, locations, ChatProjectJsonContext.Default.PublicationLocations, token),
            true, cancellationToken);
    }

    private async Task ReleasePublicationAsync(Guid projectStateId, RepositoryIdentity project, Dictionary<Guid, string> locations)
    {
        var checkout = locations[projectStateId];
        await RequireProjectAsync(projectStateId, project, checkout, CancellationToken.None).ConfigureAwait(false);
        var path = ProjectStoragePaths.ConversationStateFile(checkout);
        if (!File.Exists(path))
        {
            return;
        }

        var current = await ReadDocumentAsync(path, projectStateId, project, CancellationToken.None).ConfigureAwait(false);
        var legacy = await ReadDocumentAsync(LegacyPathFor(projectStateId, project), projectStateId, project, CancellationToken.None)
            .ConfigureAwait(false);

        // Retain the location while current uncertainty or a superseded legacy intent needs to be fenced.
        if (current.Proposals.Any(IsUnresolved) || legacy.Proposals.Any(IsUnresolved))
        {
            return;
        }

        locations.Remove(projectStateId);
        await WriteLocationsAsync(project, locations, CancellationToken.None).ConfigureAwait(false);
    }

    private string LocationsPath(RepositoryIdentity project)
    {
        return Path.Combine(_root, "publication", ProjectKey(project) + ".json");
    }

    private static async Task RequireProjectAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, bool allowRetired = false)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RequireRegistrationAsync(projectStateId, project, checkout, cancellationToken, allowRetired).ConfigureAwait(false);
    }

    private static async Task RequireRegistrationAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, bool allowRetired = false)
    {
        var configuration = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
        if (configuration is not null && configuration.ProjectStateId == projectStateId && configuration.Identity == project
            && (configuration.IsActive() || (allowRetired && configuration is { Removed: true, RelinkSource: null, })))
        {
            return;
        }

        throw new InvalidOperationException("The checkout's DevAgents project registration is no longer active.");
    }

    private static async Task MigrateAsync(string legacy, string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(legacy);
        ProjectStoragePaths.RequireOrdinaryFile(legacy + ".lock");
        var claim = await AcquireAsync(legacy + ".lock", cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var bytes = await File.ReadAllBytesAsync(legacy, cancellationToken).ConfigureAwait(false);
        var data = JsonSerializer.Deserialize(bytes, ChatProjectJsonContext.Default.ChatProjectData)
            ?? throw new InvalidDataException("Legacy Chat state is empty.");
        data.Validate(projectStateId, project);
        await ProjectStoragePaths.WriteAtomicAsync(path, bytes, false, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<FileStream> AcquireAsync(string path, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private string LegacyPathFor(in Guid projectStateId, RepositoryIdentity project)
    {
        return Path.Combine(_root, projectStateId.ToString("N"), ProjectKey(project) + ".json");
    }

    private static string ProjectKey(RepositoryIdentity project)
    {
        return ChatProjectData.Digest(FormattableString.Invariant(
            $"{project.Provider}|{project.ApiBaseUri.AbsoluteUri}|{project.RepositoryId}"));
    }

    private static async Task<ChatProjectData> ReadDocumentAsync(string path, Guid projectStateId, RepositoryIdentity project,
        CancellationToken cancellationToken)
    {
        ProjectStoragePaths.RequireOrdinaryFile(path);
        if (!File.Exists(path))
        {
            return ChatProjectData.Empty(projectStateId, project);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        var data = await JsonSerializer.DeserializeAsync(stream, ChatProjectJsonContext.Default.ChatProjectData, cancellationToken)
            .ConfigureAwait(false) ?? throw new InvalidDataException("Chat state is empty.");
        data.Validate(projectStateId, project);
        return data;
    }

    private sealed class ProjectClaim(string path, FileStream claim, ChatProjectData data, string checkout) : IChatProjectClaim
    {
        public ChatProjectData Data { get; private set; } = data;

        public async Task WriteAsync(ChatProjectData data, CancellationToken cancellationToken)
        {
            await RequireProjectAsync(Data.WorkspaceId, Data.Project, checkout, cancellationToken).ConfigureAwait(false);
            await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
            data.Validate(Data.WorkspaceId, Data.Project);
            data.ValidateTransition(Data);
            await ProjectStoragePaths.WriteAtomicAsync(path,
                (stream, token) => JsonSerializer.SerializeAsync(stream, data, ChatProjectJsonContext.Default.ChatProjectData, token), true,
                cancellationToken).ConfigureAwait(false);
            Data = data;
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }

    private sealed class PublicationClaim(ChatProjectStore store, FileStream claim, Guid projectStateId, RepositoryIdentity project,
        Dictionary<Guid, string> locations) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await store.ReleasePublicationAsync(projectStateId, project, locations).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or InvalidOperationException
                or UnauthorizedAccessException or ArgumentException or JsonException)
            {
                // Keep the durable location when it is unsafe to determine whether publication completed.
            }
            finally
            {
                await claim.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}