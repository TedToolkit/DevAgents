// -----------------------------------------------------------------------
// <copyright file="ChatProjectStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Persistence;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Chat;

[Singleton<IChatProjectStore>]
public sealed partial class ChatProjectStore : IChatProjectStore
{
    private readonly string _root;

    private readonly FileLockOptions _fileLockOptions;

    private readonly FileStatCache<ChatProjectData> _documentCache = new();

    public ChatProjectStore(IOptions<FileLockOptions>? fileLockOptions = null)
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "chat"),
            fileLockOptions?.Value)
    {
    }

    internal ChatProjectStore(string root, FileLockOptions? fileLockOptions = null)
    {
        _root = Path.GetFullPath(root);
        _fileLockOptions = fileLockOptions ?? new();
    }

    public bool HasStoredConversation(Guid projectStateId, RepositoryIdentity project, string checkout)
    {
        return File.Exists(LocalPath(checkout)) || File.Exists(PreviousLocalPath(checkout))
            || File.Exists(PathFor(projectStateId, project));
    }

    public async Task<ChatProjectData> ReadProjectAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var path = LocalPath(checkout);
        if (!File.Exists(path) && (File.Exists(PathFor(projectStateId, project)) || File.Exists(PreviousLocalPath(checkout))))
        {
            var migration = await ClaimProjectAsync(projectStateId, project, checkout, cancellationToken, legacyTaskIds)
                .ConfigureAwait(false);
            await migration.DisposeAsync().ConfigureAwait(false);
        }

        var data = await ReadDocumentAsync(path, projectStateId, project, cancellationToken, legacyTaskIds).ConfigureAwait(false);
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        return data;
    }

    public async Task<IChatProjectClaim> ClaimProjectAsync(Guid projectStateId, RepositoryIdentity project, string checkout,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null)
    {
        await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
        await ProjectStoragePaths.InitializeAsync(checkout, cancellationToken).ConfigureAwait(false);
        var legacy = File.Exists(PreviousLocalPath(checkout)) ? PreviousLocalPath(checkout) : PathFor(projectStateId, project);
        return await ClaimCoreAsync(LocalPath(checkout), projectStateId, project, legacy, cancellationToken,
                legacyTaskIds, checkout)
            .ConfigureAwait(false);
    }

    public Task<ChatProjectData> ReadAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return ReadDocumentAsync(PathFor(workspaceId, project), workspaceId, project, cancellationToken);
    }

    public Task<IChatProjectClaim> ClaimAsync(Guid workspaceId, RepositoryIdentity project, CancellationToken cancellationToken)
    {
        return ClaimCoreAsync(PathFor(workspaceId, project), workspaceId, project, null, cancellationToken);
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned claim owns the stream; the failure path disposes it.")]
    private async Task<IChatProjectClaim> ClaimCoreAsync(string path, Guid workspaceId, RepositoryIdentity project,
        string? legacyPath, CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null,
        string? checkout = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        CheckFile(path);
        CheckFile(path + ".lock");
        var claim = await AcquireAsync(path + ".lock", cancellationToken).ConfigureAwait(false);
        try
        {
            if (checkout is not null)
            {
                await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, workspaceId, project, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (legacyPath is not null && !File.Exists(path) && File.Exists(legacyPath))
            {
                await MigrateAsync(legacyPath, path, workspaceId, project, legacyTaskIds, cancellationToken).ConfigureAwait(false);
            }

            var data = await ReadDocumentAsync(path, workspaceId, project, cancellationToken, legacyTaskIds).ConfigureAwait(false);
            return new ProjectClaim(path, claim, data, checkout, _documentCache);
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string LocalPath(string checkout)
    {
        return ProjectStoragePaths.ConversationStateFile(checkout);
    }

    private static string PreviousLocalPath(string checkout)
    {
        return Path.Combine(ProjectStoragePaths.SubdirectoryFor(checkout, "conversations"), "project.json");
    }

    private async Task MigrateAsync(string source, string destination, Guid projectStateId, RepositoryIdentity project,
        IReadOnlyDictionary<int, Guid>? legacyTaskIds, CancellationToken cancellationToken)
    {
        CheckFile(source);
        CheckFile(source + ".lock");
        var claim = await AcquireAsync(source + ".lock", cancellationToken).ConfigureAwait(false);
        await using var lifetime = claim.ConfigureAwait(false);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var migrated = await ReadDocumentAsync(source, projectStateId, project, cancellationToken, legacyTaskIds)
                .ConfigureAwait(false);
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, migrated, ChatProjectJsonContext.Default.ChatProjectData, cancellationToken)
                    .ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            _documentCache.Invalidate(destination);
            File.Move(temporary, destination);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope",
        Justification = "The returned publication claim owns the stream; the failure path disposes it.")]
    public async Task<IAsyncDisposable> ClaimPublicationAsync(RepositoryIdentity project, CancellationToken cancellationToken,
        Guid? projectStateId = null, string? checkout = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var path = Path.Combine(_root, "publication", ProjectKey(project) + ".lock");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        CheckFile(path);
        var claim = await AcquireAsync(path, cancellationToken).ConfigureAwait(false);
        try
        {
            if (projectStateId is { } stateId && checkout is not null)
            {
                await VerifyPublicationOwnerAsync(project, stateId, checkout, cancellationToken).ConfigureAwait(false);
            }

            return claim;
        }
        catch
        {
            await claim.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task VerifyPublicationOwnerAsync(RepositoryIdentity project, Guid projectStateId, string checkout,
        CancellationToken cancellationToken)
    {
        checkout = WorkspacePaths.Resolve(checkout, ".");
        await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, projectStateId, project, cancellationToken)
            .ConfigureAwait(false);
        var pending = await ReadPublicationsAsync(project, cancellationToken).ConfigureAwait(false);
        var relocated = false;
        for (var index = 0; index < pending.Length; index++)
        {
            var publication = pending[index];
            if (publication.ProjectStateId != projectStateId || publication.Checkout is not { } previous
                || Path.GetRelativePath(previous, checkout) == ".")
            {
                continue;
            }

            if (!Directory.Exists(previous))
            {
                throw new PublicationHistoryException();
            }

            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(previous, cancellationToken).ConfigureAwait(false);
            var registration = await RepositoryLocalProjectStore.ReadConfigurationAsync(previous, cancellationToken).ConfigureAwait(false);
            if (registration is not { Removed: true, RelinkSource: null, RelinkDestination: not null, }
                || registration.ProjectStateId != projectStateId || registration.Identity != project)
            {
                throw new PublicationHistoryException(
                    "An earlier checkout owns this project's publication history. Reconcile it there first.");
            }

            if (Path.GetRelativePath(registration.RelinkDestination, checkout) != ".")
            {
                throw new PublicationHistoryException("The replacement checkout is missing unresolved publication history.");
            }

            var original = await ReadNativePublicationIntentsAsync(LocalPath(previous), projectStateId, project, cancellationToken)
                .ConfigureAwait(false);
            var evidence = original.SingleOrDefault(item => item.DecisionId == publication.DecisionId
                && item.OperationMarker == publication.OperationMarker && item.Title == publication.Title
                && item.GoalMarker == publication.GoalMarker);
            var current = await ReadNativePublicationIntentsAsync(LocalPath(checkout), projectStateId, project, cancellationToken,
                acceptCompleted: true).ConfigureAwait(false);
            if (evidence is null || !current.Contains(evidence)
                || (publication.PayloadDigest is not null && (publication.PayloadDigest != evidence.PayloadDigest
                    || publication.ContextDigest != evidence.ContextDigest || publication.ApprovedAt != evidence.ApprovedAt)))
            {
                throw new PublicationHistoryException("The replacement checkout is missing unresolved publication history.");
            }

            pending[index] = publication with { Checkout = checkout, };
            relocated = true;
        }

        if (!relocated)
        {
            return;
        }

        await WritePublicationsAsync(project, pending, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid?> FindUnresolvedPublicationAsync(RepositoryIdentity project, string goalMarker, string title,
        string currentOperation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        var pending = await ReadPublicationsAsync(project, cancellationToken).ConfigureAwait(false);
        var matched = pending.FirstOrDefault(item => item.OperationMarker != currentOperation
            && (item.GoalMarker == goalMarker || string.Equals(item.Title, title, StringComparison.OrdinalIgnoreCase)));
        if (matched is not null)
        {
            return matched.DecisionId;
        }

        if (!Directory.Exists(_root))
        {
            return null;
        }

        foreach (var directory in Directory.EnumerateDirectories(_root))
        {
            if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out var workspaceId))
            {
                continue;
            }

            var unresolved = await ReadNativePublicationIntentsAsync(PathFor(workspaceId, project), workspaceId, project,
                cancellationToken).ConfigureAwait(false);
            var match = unresolved.FirstOrDefault(item => item.OperationMarker != currentOperation
                && (item.GoalMarker == goalMarker || string.Equals(item.Title, title, StringComparison.OrdinalIgnoreCase)));
            if (match is not null)
            {
                return match.DecisionId;
            }
        }

        return null;
    }

    private static async Task<IReadOnlyList<PendingIssuePublication>> ReadNativePublicationIntentsAsync(string path, Guid workspaceId,
        RepositoryIdentity project, CancellationToken cancellationToken, bool acceptCompleted = false)
    {
        CheckFile(path);
        if (!File.Exists(path))
        {
            return [];
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        if (root.GetProperty("workspaceId").GetGuid() != workspaceId
            || root.GetProperty("schemaVersion").GetInt32() != 1
            || root.GetProperty("project").Deserialize(ChatProjectJsonContext.Default.RepositoryIdentity) != project)
        {
            throw new InvalidDataException("Legacy publication history belongs to another Project or schema.");
        }

        // Historical Task-scoped Chat data may contain UUIDs. Publication recovery needs only its immutable native operation.
        var result = new List<PendingIssuePublication>();
        foreach (var proposal in root.GetProperty("proposals").EnumerateArray())
        {
            var decision = proposal.GetProperty("decision");
            if (!Enum.TryParse<ChatDecisionKind>(decision.GetProperty("kind").GetString(), true, out var kind)
                || !Enum.TryParse<ChatDecisionState>(decision.GetProperty("state").GetString(), true, out var state)
                || !Enum.IsDefined(kind) || !Enum.IsDefined(state))
            {
                throw new InvalidDataException("Legacy publication history contains an invalid decision.");
            }

            if (kind != ChatDecisionKind.PublishIssue || (state != ChatDecisionState.Reconcile
                    && (!acceptCompleted || state != ChatDecisionState.Completed)))
            {
                continue;
            }

            var id = decision.GetProperty("id").GetGuid();
            var objective = proposal.GetProperty("objective").GetString();
            var operation = proposal.GetProperty("operationMarker").GetString();
            var issueTitle = proposal.GetProperty("issueTitle").GetString();
            var body = proposal.GetProperty("issueBody").GetString();
            if (state == ChatDecisionState.Completed && (!decision.TryGetProperty("issue", out var issue)
                    || issue.ValueKind != JsonValueKind.Object || issue.GetProperty("title").GetString() != issueTitle
                    || issue.GetProperty("body").GetString() != body))
            {
                continue;
            }

            string[]? issueLabels = null;
            if (proposal.TryGetProperty("issueLabels", out var labelsProp) && labelsProp.ValueKind == JsonValueKind.Array)
            {
                issueLabels = labelsProp.EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!)
                    .Where(item => !string.IsNullOrWhiteSpace(item))
                    .ToArray();
            }

            var issueMilestone = proposal.TryGetProperty("issueMilestone", out var milestoneProp)
                && milestoneProp.ValueKind == JsonValueKind.String
                ? milestoneProp.GetString()
                : null;

            var payloadDigest = proposal.GetProperty("payloadDigest").GetString();
            var contextDigest = proposal.GetProperty("contextDigest").GetString();
            var approvedAt = proposal.TryGetProperty("approvedAt", out var approval) && approval.ValueKind == JsonValueKind.String
                ? approval.GetDateTimeOffset() : default;
            if (id == Guid.Empty || string.IsNullOrWhiteSpace(objective) || string.IsNullOrWhiteSpace(operation)
                || string.IsNullOrWhiteSpace(issueTitle)
                || string.IsNullOrWhiteSpace(body) || !body.Contains(operation, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(payloadDigest) || string.IsNullOrWhiteSpace(contextDigest) || approvedAt == default
                || IssuePublication.PayloadDigest(issueTitle, body, issueLabels, issueMilestone) != payloadDigest)
            {
                throw new InvalidDataException("Legacy publication history contains an invalid unresolved operation.");
            }

            var goal = IssuePublication.GoalMarker(objective);
            if (!body.Contains(goal, StringComparison.Ordinal))
            {
                throw new InvalidDataException("Legacy publication history contains an invalid objective marker.");
            }

            result.Add(new(id, goal, issueTitle, operation, PayloadDigest: payloadDigest, ContextDigest: contextDigest,
                ApprovedAt: approvedAt));
        }

        return result;
    }

    public async Task RecordPublicationAsync(RepositoryIdentity project, PendingIssuePublication publication,
        CancellationToken cancellationToken)
    {
        var pending = await ReadPublicationsAsync(project, cancellationToken).ConfigureAwait(false);
        var current = pending.SingleOrDefault(item => item.OperationMarker == publication.OperationMarker);
        if (current is not null && current != publication)
        {
            throw new InvalidDataException("A publication operation already has a different recorded intent.");
        }

        if (current is not null)
        {
            return;
        }

        await WritePublicationsAsync(project, [.. pending, publication,], cancellationToken).ConfigureAwait(false);
    }

    public async Task ResolvePublicationAsync(RepositoryIdentity project, string operation, CancellationToken cancellationToken)
    {
        var pending = await ReadPublicationsAsync(project, cancellationToken).ConfigureAwait(false);
        if (pending.All(item => item.OperationMarker != operation))
        {
            return;
        }

        await WritePublicationsAsync(project, pending.Where(item => item.OperationMarker != operation).ToArray(), cancellationToken)
            .ConfigureAwait(false);
    }

    private string PublicationPath(RepositoryIdentity project)
    {
        return Path.Combine(_root, "publication", ProjectKey(project) + ".json");
    }

    private async Task<PendingIssuePublication[]> ReadPublicationsAsync(RepositoryIdentity project, CancellationToken cancellationToken)
    {
        var path = PublicationPath(project);
        CheckFile(path);
        if (!File.Exists(path))
        {
            return Array.Empty<PendingIssuePublication>();
        }

        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        using var document = JsonDocument.Parse(bytes);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            var migrated = await ImportPublicationLocationsAsync(project, document.RootElement, cancellationToken).ConfigureAwait(false);
            await WritePublicationsAsync(project, migrated, cancellationToken).ConfigureAwait(false);
            return migrated;
        }

        var pending = document.RootElement.Deserialize(ChatProjectJsonContext.Default.PendingIssuePublicationArray)
            ?? throw new InvalidDataException("Publication state is empty.");
        if (pending.Any(item => item is null || item.DecisionId == Guid.Empty || string.IsNullOrWhiteSpace(item.GoalMarker)
                || string.IsNullOrWhiteSpace(item.Title) || string.IsNullOrWhiteSpace(item.OperationMarker))
            || pending.Any(item => (item.ProjectStateId is null) != (item.Checkout is null) || item.ProjectStateId == Guid.Empty
                || (item.Checkout is not null && !Path.IsPathFullyQualified(item.Checkout)))
            || pending.Any(item => (item.PayloadDigest is null) != (item.ContextDigest is null)
                || (item.PayloadDigest is null) != (item.ApprovedAt is null))
            || pending.Select(item => item.OperationMarker).Distinct().Count() != pending.Length)
        {
            throw new InvalidDataException("Publication state is invalid.");
        }

        return pending;
    }

    private static async Task<PendingIssuePublication[]> ImportPublicationLocationsAsync(RepositoryIdentity project, JsonElement root,
        CancellationToken cancellationToken)
    {
        var locations = root.Deserialize(ChatProjectJsonContext.Default.PublicationLocations)
            ?? throw new InvalidDataException("The native publication locations are invalid.");
        var result = new Dictionary<string, PendingIssuePublication>(StringComparer.Ordinal);
        foreach (var (projectStateId, checkout) in locations)
        {
            if (projectStateId == Guid.Empty || !Path.IsPathFullyQualified(checkout))
            {
                throw new InvalidDataException("The native publication locations are invalid.");
            }

            await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
            var configuration = await RepositoryLocalProjectStore.ReadConfigurationAsync(checkout, cancellationToken).ConfigureAwait(false);
            if (configuration is null || configuration.ProjectStateId != projectStateId || configuration.Identity != project
                || (!configuration.IsActive() && configuration is not { Removed: true, RelinkSource: null, }))
            {
                throw new InvalidDataException("A prior publication's Project registration is unavailable.");
            }

            var path = LocalPath(checkout);
            if (!File.Exists(path))
            {
                throw new IOException("A prior publication's conversation state is unavailable. Restore the owning checkout.");
            }

            foreach (var pending in await ReadNativePublicationIntentsAsync(path, projectStateId, project, cancellationToken)
                .ConfigureAwait(false))
            {
                if (result.TryGetValue(pending.OperationMarker, out var existing) && existing != pending)
                {
                    throw new InvalidDataException("The native publication locations have conflicting operation history.");
                }

                result[pending.OperationMarker] = pending with { ProjectStateId = projectStateId, Checkout = checkout, };
            }
        }

        return [.. result.Values,];
    }

    private async Task WritePublicationsAsync(RepositoryIdentity project, PendingIssuePublication[] pending,
        CancellationToken cancellationToken)
    {
        var path = PublicationPath(project);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                FileOptions.Asynchronous | FileOptions.WriteThrough);
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, pending, ChatProjectJsonContext.Default.PendingIssuePublicationArray,
                    cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            CheckFile(path);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private Task<Stream> AcquireAsync(string path, in CancellationToken cancellationToken)
    {
        return FileLock.AcquireAsync(path, null, _fileLockOptions.ProjectStoreRetryDelay, cancellationToken, CheckFile);
    }

    private string PathFor(in Guid workspaceId, RepositoryIdentity project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (workspaceId == Guid.Empty || project.RepositoryId <= 0 || !project.ApiBaseUri.IsAbsoluteUri)
        {
            throw new ArgumentException("A registered Workspace and Project are required.");
        }

        return Path.Combine(_root, workspaceId.ToString("N"), ProjectKey(project) + ".json");
    }

    private static string ProjectKey(RepositoryIdentity project)
    {
        return ChatProjectData.Digest(FormattableString.Invariant(
            $"{project.Provider}|{project.ApiBaseUri.AbsoluteUri}|{project.RepositoryId}"));
    }

    private async Task<ChatProjectData> ReadDocumentAsync(string path, Guid workspaceId, RepositoryIdentity project,
        CancellationToken cancellationToken, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null)
    {
        CheckFile(path);
        if (legacyTaskIds is null && _documentCache.TryGet(path, out var cached)
            && cached.WorkspaceId == workspaceId && cached.Project == project)
        {
            return cached;
        }

        if (!File.Exists(path))
        {
            return ChatProjectData.Empty(workspaceId, project);
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        await using var lifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = (legacyTaskIds is null ? document.RootElement.Deserialize(ChatProjectJsonContext.Default.ChatProjectData)
            : LegacyTaskState.UpgradeChatState(document.RootElement, legacyTaskIds)
                .Deserialize(ChatProjectJsonContext.Default.ChatProjectData))
            ?? throw new InvalidDataException("Chat state is empty.");
        data.Validate(workspaceId, project);
        if (legacyTaskIds is null)
        {
            _documentCache.Set(path, data);
        }

        return data;
    }

    private static void CheckFile(string path)
    {
        if (new FileInfo(path).LinkTarget is null && !Directory.Exists(path))
        {
            return;
        }

        throw new InvalidDataException("Chat state and claims must be ordinary files.");
    }

    private sealed class ProjectClaim(string path, Stream claim, ChatProjectData data, string? checkout,
        FileStatCache<ChatProjectData> documentCache) : IChatProjectClaim
    {
        public ChatProjectData Data { get; private set; } = data;

        public async Task WriteAsync(ChatProjectData data, CancellationToken cancellationToken)
        {
            if (checkout is not null)
            {
                await GitCheckoutInspector.RequireUntrackedProjectStorageAsync(checkout, cancellationToken).ConfigureAwait(false);
                await RepositoryLocalProjectStore.RequireActiveProjectAsync(checkout, Data.WorkspaceId, Data.Project, cancellationToken)
                    .ConfigureAwait(false);
            }

            data.Validate(Data.WorkspaceId, Data.Project);
            data.ValidateTransition(Data);
            var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096,
                    FileOptions.Asynchronous | FileOptions.WriteThrough);
                await using (stream.ConfigureAwait(false))
                {
                    await JsonSerializer.SerializeAsync(stream, data, ChatProjectJsonContext.Default.ChatProjectData, cancellationToken)
                        .ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                CheckFile(path);
                documentCache.Invalidate(path);
                File.Move(temporary, path, true);
                documentCache.Set(path, data);
                Data = data;
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        public ValueTask DisposeAsync()
        {
            return claim.DisposeAsync();
        }
    }
}