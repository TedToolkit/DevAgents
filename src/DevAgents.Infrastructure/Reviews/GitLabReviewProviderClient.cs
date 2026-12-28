// -----------------------------------------------------------------------
// <copyright file="GitLabReviewProviderClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Reviews;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Reviews;

[Singleton<IReviewProviderClient>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitLabReviewProviderClient : IReviewProviderClient, IDisposable
{
    private const int MAX_FILE_PATCH_CHARS = 120_000;

    private readonly HttpClient _httpClient;

    private readonly SocketsHttpHandler? _handler;

    private readonly bool _ownsClient;

    public GitLabReviewProviderClient(IOptions<ProviderClientOptions>? providerOptions = null)
    {
        var timeout = (providerOptions?.Value ?? new()).GitLabApiTimeout;
        _handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        };
        _httpClient = new(_handler, disposeHandler: true) { Timeout = timeout, };
        _ownsClient = true;
    }

    internal GitLabReviewProviderClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _ownsClient = false;
    }

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitLab;
        }
    }

    public void Dispose()
    {
        if (!_ownsClient)
        {
            return;
        }

        _httpClient.Dispose();
        _handler?.Dispose();
    }

    public async Task<ReviewSnapshot> FetchSnapshotAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        NativeAccount? currentUser,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var mrUri = BuildApiUri(project.ApiBaseUri, $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}");
        using var mrDoc = await GetJsonAsync(mrUri, token, cancellationToken).ConfigureAwait(false);
        var mrRoot = mrDoc.RootElement;

        var baseSha = ReadString(mrRoot, "diff_refs", "base_sha") ?? "";
        var startSha = ReadString(mrRoot, "diff_refs", "start_sha");
        var headSha = ReadString(mrRoot, "diff_refs", "head_sha") ?? ReadString(mrRoot, "sha") ?? "";

        var files = await FetchDiffsAsync(project, pullRequestNumber, token, cancellationToken).ConfigureAwait(false);
        var threads = await FetchDiscussionsAsync(project, pullRequestNumber, token, currentUser, cancellationToken)
            .ConfigureAwait(false);

        return new ReviewSnapshot(
            pullRequestNumber,
            baseSha,
            headSha,
            DateTimeOffset.UtcNow,
            files,
            threads,
            "GitLab API",
            IsAvailable: true,
            StartSha: startSha);
    }

    public async Task<string?> GetCurrentHeadShaAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var mrUri = BuildApiUri(project.ApiBaseUri, $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}");
        using var mrDoc = await GetJsonAsync(mrUri, token, cancellationToken).ConfigureAwait(false);
        return ReadString(mrDoc.RootElement, "diff_refs", "head_sha") ?? ReadString(mrDoc.RootElement, "sha");
    }

    public async Task<ReviewProviderPublishResult> PublishReviewAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        ReviewProviderPublishPayload payload,
        string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var commentIds = new Dictionary<string, string?>(StringComparer.Ordinal);
        var fallbackIds = new List<string>();
        var fallbackBodies = new List<string>();

        var discussionsUri = BuildApiUri(
            project.ApiBaseUri,
            $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/discussions");

        foreach (var inline in payload.InlineComments)
        {
            var position = new GitLabDiscussionPositionPayload(
                "text",
                payload.BaseSha,
                payload.StartSha ?? payload.BaseSha,
                payload.CommitSha,
                inline.Path,
                inline.Path,
                inline.Side == ReviewDiffSide.Left ? null : inline.Line,
                inline.Side == ReviewDiffSide.Left ? inline.Line : null);
            var discussionPayload = new GitLabCreateDiscussionPayload(inline.Body, position);
            var json = JsonSerializer.Serialize(discussionPayload, ReviewProviderJsonContext.Default.GitLabCreateDiscussionPayload);

            using var request = CreateRequest(HttpMethod.Post, discussionsUri, token);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    using var doc = JsonDocument.Parse(body);
                    commentIds[inline.FindingId] = ReadString(doc.RootElement, "id");
                }
            }
            else if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                fallbackIds.Add(inline.FindingId);
                fallbackBodies.Add($"- `{inline.Path}:{inline.Line}`: {inline.Body}");
            }
            else
            {
                throw new InvalidOperationException(
                    $"GitLab discussion creation failed ({(int)response.StatusCode}): {TruncateError(body)}");
            }
        }

        var summaryText = payload.SummaryBody;
        if (fallbackBodies.Count > 0)
        {
            summaryText = string.IsNullOrWhiteSpace(summaryText)
                ? $"### General Notes\n{string.Join('\n', fallbackBodies)}"
                : $"{summaryText}\n\n### General Notes\n{string.Join('\n', fallbackBodies)}";
        }

        string? noteId = null;
        if (!string.IsNullOrWhiteSpace(summaryText))
        {
            var notesUri = BuildApiUri(
                project.ApiBaseUri,
                $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/notes");
            var noteJson = JsonSerializer.Serialize(
                new GitLabCreateNotePayload(summaryText), ReviewProviderJsonContext.Default.GitLabCreateNotePayload);
            using var noteRequest = CreateRequest(HttpMethod.Post, notesUri, token);
            noteRequest.Content = new StringContent(noteJson, Encoding.UTF8, "application/json");
            using var noteResponse = await _httpClient.SendAsync(noteRequest, cancellationToken).ConfigureAwait(false);
            var noteBody = await noteResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!noteResponse.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"GitLab summary note failed ({(int)noteResponse.StatusCode}): {TruncateError(noteBody)}");
            }

            if (!string.IsNullOrWhiteSpace(noteBody))
            {
                using var doc = JsonDocument.Parse(noteBody);
                if (doc.RootElement.TryGetProperty("id", out var idElem) && idElem.TryGetInt64(out var id))
                {
                    noteId = id.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        if (payload.Verdict == ReviewVerdict.Approve)
        {
            var approveUri = BuildApiUri(
                project.ApiBaseUri,
                $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/approve");
            using var approveRequest = CreateRequest(HttpMethod.Post, approveUri, token);
            using var approveResponse = await _httpClient.SendAsync(approveRequest, cancellationToken).ConfigureAwait(false);
            if (!approveResponse.IsSuccessStatusCode)
            {
                var err = await approveResponse.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new InvalidOperationException(
                    $"GitLab MR approval failed ({(int)approveResponse.StatusCode}): {TruncateError(err)}");
            }
        }

        return new ReviewProviderPublishResult(noteId, commentIds, fallbackIds);
    }

    public async Task<IReadOnlyDictionary<string, string?>> ResolveThreadsAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        IReadOnlyList<string> threadIds,
        string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(threadIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (threadIds.Count == 0)
        {
            return results;
        }

        var json = JsonSerializer.Serialize(
            new GitLabResolveDiscussionPayload(true), ReviewProviderJsonContext.Default.GitLabResolveDiscussionPayload);

        foreach (var threadId in threadIds)
        {
            try
            {
                var uri = BuildApiUri(
                    project.ApiBaseUri,
                    $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/discussions/{Uri.EscapeDataString(threadId)}");
                using var request = CreateRequest(HttpMethod.Put, uri, token);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    results[threadId] = null;
                }
                else
                {
                    results[threadId] = $"HTTP {(int)response.StatusCode}";
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                results[threadId] = ex.Message;
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<ReviewDiffFile>> FetchDiffsAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        CancellationToken cancellationToken)
    {
        var files = new List<ReviewDiffFile>();
        for (var page = 1; page <= 10; page++)
        {
            var uri = BuildApiUri(
                project.ApiBaseUri,
                $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/diffs?per_page=100&page={page}");
            using var doc = await GetJsonAsync(uri, token, cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                break;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var newPath = ReadString(item, "new_path") ?? "";
                var oldPath = ReadString(item, "old_path");
                var path = string.IsNullOrWhiteSpace(newPath) ? oldPath ?? "" : newPath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var isNew = ReadBool(item, "new_file");
                var isDeleted = ReadBool(item, "deleted_file");
                var isRenamed = ReadBool(item, "renamed_file");
                var status = TaskDeliveryDiffFileStatus.Modified;
                if (isNew)
                {
                    status = TaskDeliveryDiffFileStatus.Added;
                }
                else if (isDeleted)
                {
                    status = TaskDeliveryDiffFileStatus.Deleted;
                }
                else if (isRenamed)
                {
                    status = TaskDeliveryDiffFileStatus.Renamed;
                }

                var patch = ReadString(item, "diff") ?? "";
                var isBinary = string.IsNullOrEmpty(patch) && !isNew && !isDeleted && !isRenamed;
                var (insertions, deletions) = CountPatchLines(patch);
                var isTruncated = false;
                string? notice = null;
                if (patch.Length > MAX_FILE_PATCH_CHARS)
                {
                    patch = patch[..MAX_FILE_PATCH_CHARS];
                    isTruncated = true;
                    notice = "Diff truncated because the file patch exceeds the display limit.";
                }

                files.Add(new ReviewDiffFile(
                    path,
                    status,
                    insertions,
                    deletions,
                    isBinary,
                    isTruncated,
                    patch,
                    isRenamed ? oldPath : null,
                    Notice: notice));
            }

            if (doc.RootElement.GetArrayLength() < 100)
            {
                break;
            }
        }

        return files;
    }

    private async Task<IReadOnlyList<ReviewNativeThread>> FetchDiscussionsAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        NativeAccount? currentUser,
        CancellationToken cancellationToken)
    {
        var threads = new List<ReviewNativeThread>();
        var uri = BuildApiUri(
            project.ApiBaseUri,
            $"projects/{project.RepositoryId}/merge_requests/{pullRequestNumber}/discussions?per_page=100");
        try
        {
            using var doc = await GetJsonAsync(uri, token, cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return threads;
            }

            foreach (var disc in doc.RootElement.EnumerateArray())
            {
                var id = ReadString(disc, "id");
                if (string.IsNullOrWhiteSpace(id) || !disc.TryGetProperty("notes", out var notes)
                    || notes.ValueKind != JsonValueKind.Array || notes.GetArrayLength() == 0)
                {
                    continue;
                }

                var firstNote = notes[0];
                var resolvable = ReadBool(firstNote, "resolvable");
                if (!resolvable)
                {
                    continue;
                }

                var resolved = ReadBool(firstNote, "resolved");
                var state = resolved ? ReviewThreadState.Resolved : ReviewThreadState.Open;

                string? filePath = null;
                var side = ReviewDiffSide.Right;
                int? line = null;
                if (firstNote.TryGetProperty("position", out var pos) && pos.ValueKind == JsonValueKind.Object)
                {
                    filePath = ReadString(pos, "new_path") ?? ReadString(pos, "old_path");
                    var newLine = ReadNullableInt(pos, "new_line");
                    var oldLine = ReadNullableInt(pos, "old_line");
                    if (newLine is not null)
                    {
                        side = ReviewDiffSide.Right;
                        line = newLine;
                    }
                    else if (oldLine is not null)
                    {
                        side = ReviewDiffSide.Left;
                        line = oldLine;
                    }
                }

                var comments = new List<ReviewNativeComment>();
                foreach (var note in notes.EnumerateArray())
                {
                    if (ReadBool(note, "system"))
                    {
                        continue;
                    }

                    var noteId = note.TryGetProperty("id", out var nid) && nid.TryGetInt64(out var nidVal)
                        ? nidVal.ToString(CultureInfo.InvariantCulture)
                        : Guid.NewGuid().ToString("N");
                    NativeAccount? author = null;
                    if (note.TryGetProperty("author", out var authorElem) && authorElem.ValueKind == JsonValueKind.Object)
                    {
                        var username = ReadString(authorElem, "username");
                        if (!string.IsNullOrWhiteSpace(username))
                        {
                            var name = ReadString(authorElem, "name");
                            var avatarStr = ReadString(authorElem, "avatar_url");
                            var avatar = Uri.TryCreate(avatarStr, UriKind.Absolute, out var a) ? a : null;
                            var authorId = authorElem.TryGetProperty("id", out var aid) && aid.TryGetInt64(out var aidVal) ? aidVal : 0;
                            author = new(authorId, username) { DisplayName = name, AvatarUrl = avatar, };
                        }
                    }

                    var body = ReadString(note, "body") ?? "";
                    var createdAt = ReadDateTimeOffset(note, "created_at") ?? DateTimeOffset.UtcNow;
                    var updatedAt = ReadDateTimeOffset(note, "updated_at");
                    comments.Add(new ReviewNativeComment(noteId, author, body, createdAt, updatedAt));
                }

                if (comments.Count == 0)
                {
                    continue;
                }

                var firstAuthor = comments[0].Author;
                var authoredByCurrentUser = currentUser is not null
                    && firstAuthor is not null
                    && string.Equals(firstAuthor.Login, currentUser.Login, StringComparison.OrdinalIgnoreCase);

                threads.Add(new ReviewNativeThread(
                    id,
                    state,
                    filePath,
                    side,
                    line,
                    line,
                    firstAuthor,
                    comments,
                    authoredByCurrentUser));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            return [];
        }

        return threads;
    }

    private static (int Insertions, int Deletions) CountPatchLines(string patch)
    {
        if (string.IsNullOrWhiteSpace(patch))
        {
            return (0, 0);
        }

        var ins = 0;
        var del = 0;
        foreach (var line in patch.Split('\n'))
        {
            if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith('+', StringComparison.Ordinal))
            {
                ins++;
            }
            else if (line.StartsWith('-', StringComparison.Ordinal))
            {
                del++;
            }
        }

        return (ins, del);
    }

    private async Task<JsonDocument> GetJsonAsync(Uri uri, string token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, uri, token);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"GitLab request failed ({(int)response.StatusCode}): {TruncateError(content)}");
        }

        return JsonDocument.Parse(content);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, string token)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("PRIVATE-TOKEN", token);
        request.Headers.UserAgent.Add(new("DevAgents", "1.0"));
        request.Headers.Accept.Add(new("application/json"));
        return request;
    }

    private static Uri BuildApiUri(Uri apiBaseUri, string relativePath)
    {
        var baseStr = apiBaseUri.AbsoluteUri.TrimEnd('/');
        return new($"{baseStr}/{relativePath.TrimStart('/')}", UriKind.Absolute);
    }

    private static bool TryGetPropertyPath(in JsonElement element, out JsonElement target, params string[] path)
    {
        target = element;
        foreach (var segment in path)
        {
            if (target.ValueKind != JsonValueKind.Object || !target.TryGetProperty(segment, out target))
            {
                return false;
            }
        }

        return true;
    }

    private static string? ReadString(in JsonElement element, params string[] path)
    {
        return TryGetPropertyPath(element, out var target, path) && target.ValueKind == JsonValueKind.String
            ? target.GetString()
            : null;
    }

    private static int? ReadNullableInt(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetInt32(out var value) ? value : null;
    }

    private static bool ReadBool(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.ValueKind == JsonValueKind.True;
    }

    private static DateTimeOffset? ReadDateTimeOffset(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetDateTimeOffset(out var value) ? value : null;
    }

    private static string TruncateError(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[..300];
    }
}