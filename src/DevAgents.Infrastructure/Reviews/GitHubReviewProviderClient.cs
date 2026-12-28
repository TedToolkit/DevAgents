// -----------------------------------------------------------------------
// <copyright file="GitHubReviewProviderClient.cs" company="TedToolkit">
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
public sealed class GitHubReviewProviderClient : IReviewProviderClient, IDisposable
{
    private const int MAX_FILE_PATCH_CHARS = 120_000;

    private readonly HttpClient _httpClient;

    private readonly SocketsHttpHandler? _handler;

    private readonly bool _ownsClient;

    public GitHubReviewProviderClient(IOptions<ProviderClientOptions>? providerOptions = null)
    {
        var timeout = (providerOptions?.Value ?? new()).GitHubApiTimeout;
        _handler = new()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        };
        _httpClient = new(_handler, disposeHandler: true) { Timeout = timeout, };
        _ownsClient = true;
    }

    internal GitHubReviewProviderClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _ownsClient = false;
    }

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitHub;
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

        var prUri = BuildApiUri(project.ApiBaseUri, $"repositories/{project.RepositoryId}/pulls/{pullRequestNumber}");
        using var prDoc = await GetJsonAsync(prUri, token, cancellationToken).ConfigureAwait(false);
        var prRoot = prDoc.RootElement;

        var baseSha = ReadString(prRoot, "base", "sha") ?? "";
        var headSha = ReadString(prRoot, "head", "sha") ?? "";
        var owner = ReadString(prRoot, "base", "repo", "owner", "login") ?? "";
        var repoName = ReadString(prRoot, "base", "repo", "name") ?? "";

        var files = await FetchFilesAsync(project, pullRequestNumber, token, cancellationToken).ConfigureAwait(false);
        var threads = !string.IsNullOrWhiteSpace(owner) && !string.IsNullOrWhiteSpace(repoName)
            ? await FetchReviewThreadsAsync(project.ApiBaseUri, owner, repoName, pullRequestNumber, token, currentUser, cancellationToken)
                .ConfigureAwait(false)
            : [];

        return new ReviewSnapshot(
            pullRequestNumber,
            baseSha,
            headSha,
            DateTimeOffset.UtcNow,
            files,
            threads,
            "GitHub API",
            IsAvailable: true);
    }

    public async Task<string?> GetCurrentHeadShaAsync(
        RepositoryIdentity project,
        int pullRequestNumber,
        string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var prUri = BuildApiUri(project.ApiBaseUri, $"repositories/{project.RepositoryId}/pulls/{pullRequestNumber}");
        using var prDoc = await GetJsonAsync(prUri, token, cancellationToken).ConfigureAwait(false);
        return ReadString(prDoc.RootElement, "head", "sha");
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

        var eventName = payload.Verdict switch
        {
            ReviewVerdict.Approve => "APPROVE",
            ReviewVerdict.RequestChanges => "REQUEST_CHANGES",
            _ => "COMMENT",
        };

        var comments = payload.InlineComments.Select(c =>
        {
            var side = c.Side == ReviewDiffSide.Left ? "LEFT" : "RIGHT";
            return new GitHubCreateReviewCommentPayload(
                c.Path,
                c.Line,
                side,
                c.StartLine,
                c.StartLine is not null ? side : null,
                c.Body);
        }).ToArray();

        var requestBody = new GitHubCreateReviewPayload(
            payload.CommitSha,
            payload.SummaryBody,
            eventName,
            comments);
        var json = JsonSerializer.Serialize(requestBody, ReviewProviderJsonContext.Default.GitHubCreateReviewPayload);

        var uri = BuildApiUri(project.ApiBaseUri, $"repositories/{project.RepositoryId}/pulls/{pullRequestNumber}/reviews");
        using var request = CreateRequest(HttpMethod.Post, uri, token);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var responseText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"GitHub review publication failed ({(int)response.StatusCode}): {TruncateError(responseText)}");
        }

        string? reviewId = null;
        if (!string.IsNullOrWhiteSpace(responseText))
        {
            using var doc = JsonDocument.Parse(responseText);
            if (doc.RootElement.TryGetProperty("id", out var idElem) && idElem.TryGetInt64(out var id))
            {
                reviewId = id.ToString(CultureInfo.InvariantCulture);
            }
        }

        var commentIds = new Dictionary<string, string?>(StringComparer.Ordinal);
        return new ReviewProviderPublishResult(reviewId, commentIds, []);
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

        var graphqlUri = BuildGraphQlUri(project.ApiBaseUri);
        const string mutation = """
            mutation($threadId: ID!) {
              resolveReviewThread(input: { threadId: $threadId }) {
                thread { id isResolved }
              }
            }
            """;

        foreach (var threadId in threadIds)
        {
            try
            {
                var payload = new GitHubGraphQlRequest(
                    mutation,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["threadId"] = threadId, });
                var json = JsonSerializer.Serialize(payload, ReviewProviderJsonContext.Default.GitHubGraphQlRequest);
                using var request = CreateRequest(HttpMethod.Post, graphqlUri, token);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    results[threadId] = $"HTTP {(int)response.StatusCode}";
                    continue;
                }

                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.GetArrayLength() > 0)
                {
                    results[threadId] = errors[0].TryGetProperty("message", out var msg) ? msg.GetString() : "GraphQL error";
                }
                else
                {
                    results[threadId] = null;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
            {
                results[threadId] = ex.Message;
            }
        }

        return results;
    }

    private async Task<IReadOnlyList<ReviewDiffFile>> FetchFilesAsync(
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
                $"repositories/{project.RepositoryId}/pulls/{pullRequestNumber}/files?per_page=100&page={page}");
            using var doc = await GetJsonAsync(uri, token, cancellationToken).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            {
                break;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var path = ReadString(item, "filename") ?? "";
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var rawStatus = ReadString(item, "status") ?? "modified";
                var status = rawStatus.ToUpperInvariant() switch
                {
                    "ADDED" => TaskDeliveryDiffFileStatus.Added,
                    "REMOVED" => TaskDeliveryDiffFileStatus.Deleted,
                    "RENAMED" => TaskDeliveryDiffFileStatus.Renamed,
                    "COPIED" => TaskDeliveryDiffFileStatus.Copied,
                    _ => TaskDeliveryDiffFileStatus.Modified,
                };
                var additions = ReadInt(item, "additions");
                var deletions = ReadInt(item, "deletions");
                var changes = ReadInt(item, "changes");
                var patch = ReadString(item, "patch") ?? "";
                var isBinary = string.IsNullOrEmpty(patch) && additions == 0 && deletions == 0 && changes == 0;
                if (isBinary && status == TaskDeliveryDiffFileStatus.Modified)
                {
                    status = TaskDeliveryDiffFileStatus.Binary;
                }

                var isTruncated = false;
                string? notice = null;
                if (patch.Length > MAX_FILE_PATCH_CHARS)
                {
                    patch = patch[..MAX_FILE_PATCH_CHARS];
                    isTruncated = true;
                    notice = "Diff truncated because the file patch exceeds the display limit.";
                }
                else if (string.IsNullOrEmpty(patch) && !isBinary && changes > 0)
                {
                    isTruncated = true;
                    notice = "GitHub omitted the patch for this large file diff.";
                }

                var previousPath = ReadString(item, "previous_filename");
                var blobUrlStr = ReadString(item, "blob_url");
                var blobUrl = Uri.TryCreate(blobUrlStr, UriKind.Absolute, out var parsedBlob) ? parsedBlob : null;
                files.Add(new ReviewDiffFile(
                    path, status, additions, deletions, isBinary, isTruncated, patch, previousPath, blobUrl, notice));
            }

            if (doc.RootElement.GetArrayLength() < 100)
            {
                break;
            }
        }

        return files;
    }

    private async Task<IReadOnlyList<ReviewNativeThread>> FetchReviewThreadsAsync(
        Uri apiBaseUri,
        string owner,
        string name,
        int pullRequestNumber,
        string token,
        NativeAccount? currentUser,
        CancellationToken cancellationToken)
    {
        const string query = """
            query($owner: String!, $name: String!, $number: Int!) {
              repository(owner: $owner, name: $name) {
                pullRequest(number: $number) {
                  reviewThreads(first: 100) {
                    nodes {
                      id
                      isResolved
                      isOutdated
                      path
                      diffSide
                      line
                      originalLine
                      comments(first: 50) {
                        nodes {
                          databaseId
                          body
                          createdAt
                          updatedAt
                          url
                          author {
                            login
                            avatarUrl
                          }
                        }
                      }
                    }
                  }
                }
              }
            }
            """;

        var payload = new GitHubGraphQlRequest(
            query,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["owner"] = owner,
                ["name"] = name,
                ["number"] = pullRequestNumber,
            });
        var json = JsonSerializer.Serialize(payload, ReviewProviderJsonContext.Default.GitHubGraphQlRequest);
        var graphqlUri = BuildGraphQlUri(apiBaseUri);

        try
        {
            using var request = CreateRequest(HttpMethod.Post, graphqlUri, token);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(body);
            if (!TryGetPropertyPath(doc.RootElement, out var nodes, "data", "repository", "pullRequest", "reviewThreads", "nodes")
                || nodes.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var threads = new List<ReviewNativeThread>();
            foreach (var node in nodes.EnumerateArray())
            {
                var threadId = ReadString(node, "id");
                if (string.IsNullOrWhiteSpace(threadId))
                {
                    continue;
                }

                var isResolved = ReadBool(node, "isResolved");
                var isOutdated = ReadBool(node, "isOutdated");
                var state = ReviewThreadState.Open;
                if (isResolved)
                {
                    state = ReviewThreadState.Resolved;
                }
                else if (isOutdated)
                {
                    state = ReviewThreadState.Outdated;
                }

                var filePath = ReadString(node, "path");
                var side = string.Equals(ReadString(node, "diffSide"), "LEFT", StringComparison.OrdinalIgnoreCase)
                    ? ReviewDiffSide.Left
                    : ReviewDiffSide.Right;
                var line = ReadNullableInt(node, "line");
                var originalLine = ReadNullableInt(node, "originalLine");

                var comments = new List<ReviewNativeComment>();
                if (TryGetPropertyPath(node, out var commentNodes, "comments", "nodes")
                    && commentNodes.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in commentNodes.EnumerateArray())
                    {
                        var commentId = c.TryGetProperty("databaseId", out var dbId) && dbId.TryGetInt64(out var idVal)
                            ? idVal.ToString(CultureInfo.InvariantCulture)
                            : Guid.NewGuid().ToString("N");
                        NativeAccount? author = null;
                        if (c.TryGetProperty("author", out var authorElem) && authorElem.ValueKind == JsonValueKind.Object)
                        {
                            var login = ReadString(authorElem, "login");
                            if (!string.IsNullOrWhiteSpace(login))
                            {
                                var avatarStr = ReadString(authorElem, "avatarUrl");
                                var avatar = Uri.TryCreate(avatarStr, UriKind.Absolute, out var a) ? a : null;
                                author = new(0, login) { AvatarUrl = avatar, };
                            }
                        }

                        var commentBody = ReadString(c, "body") ?? "";
                        var createdAt = ReadDateTimeOffset(c, "createdAt") ?? DateTimeOffset.UtcNow;
                        var updatedAt = ReadDateTimeOffset(c, "updatedAt");
                        var urlStr = ReadString(c, "url");
                        var url = Uri.TryCreate(urlStr, UriKind.Absolute, out var u) ? u : null;
                        comments.Add(new ReviewNativeComment(commentId, author, commentBody, createdAt, updatedAt, url));
                    }
                }

                var firstAuthor = comments.FirstOrDefault()?.Author;
                var authoredByCurrentUser = currentUser is not null
                    && firstAuthor is not null
                    && string.Equals(firstAuthor.Login, currentUser.Login, StringComparison.OrdinalIgnoreCase);

                threads.Add(new ReviewNativeThread(
                    threadId,
                    state,
                    filePath,
                    side,
                    line,
                    originalLine,
                    firstAuthor,
                    comments,
                    authoredByCurrentUser));
            }

            return threads;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return [];
        }
    }

    private async Task<JsonDocument> GetJsonAsync(Uri uri, string token, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(HttpMethod.Get, uri, token);
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"GitHub request failed ({(int)response.StatusCode}): {TruncateError(content)}");
        }

        return JsonDocument.Parse(content);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, Uri uri, string token)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new("Bearer", token);
        request.Headers.UserAgent.Add(new("DevAgents", "1.0"));
        request.Headers.Accept.Add(new("application/vnd.github+json"));
        return request;
    }

    private static Uri BuildApiUri(Uri apiBaseUri, string relativePath)
    {
        var baseStr = apiBaseUri.AbsoluteUri.TrimEnd('/');
        return new($"{baseStr}/{relativePath.TrimStart('/')}", UriKind.Absolute);
    }

    private static Uri BuildGraphQlUri(Uri apiBaseUri)
    {
        var baseStr = apiBaseUri.AbsoluteUri.TrimEnd('/');
        if (baseStr.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase))
        {
            baseStr = baseStr[..^"/api/v3".Length] + "/api";
        }

        return new($"{baseStr}/graphql", UriKind.Absolute);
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

    private static int ReadInt(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetInt32(out var value) ? value : 0;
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