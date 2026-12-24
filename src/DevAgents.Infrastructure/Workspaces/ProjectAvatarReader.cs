// -----------------------------------------------------------------------
// <copyright file="ProjectAvatarReader.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;

namespace DevAgents.Infrastructure.Workspaces;

internal static class ProjectAvatarReader
{
    private static readonly ConcurrentDictionary<Uri, SharedAvatar> _githubAccountImages = [];

    private static readonly HttpClient _client = new(new HttpClientHandler()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        CheckCertificateRevocationList = true,
    })
    { Timeout = new ProviderClientOptions().AvatarRequestTimeout, };

    private static ProviderClientOptions _providerOptions = new();

    internal static void Configure(ProviderClientOptions options)
    {
        _providerOptions = options ?? new();
    }

    internal static async Task<byte[]?> ReadGitHubAsync(Uri apiBaseUri, NativeRepository repository, string token,
        CancellationToken cancellationToken)
    {
        var customImage = await ReadGitHubCustomImageAsync(apiBaseUri, repository, token, cancellationToken).ConfigureAwait(false);
        if (CanReadGitHubImage(customImage)
            && await ReadAsync(customImage!, null, cancellationToken).ConfigureAwait(false) is { } image)
        {
            return image;
        }

        return await ReadGitHubAccountAsync(repository.AvatarUrl, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<byte[]?> ReadGitHubAccountAsync(Uri? avatarUrl, in CancellationToken cancellationToken)
    {
        if (!CanReadGitHubImage(avatarUrl))
        {
            return Task.FromResult<byte[]?>(null);
        }

        var uri = avatarUrl!;
        if (uri.Host == "avatars.githubusercontent.com")
        {
            var thumbnail = new UriBuilder(uri);
            var query = thumbnail.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(item => !item.StartsWith("s=", StringComparison.OrdinalIgnoreCase)).Append("s=64");
            thumbnail.Query = string.Join('&', query);
            uri = thumbnail.Uri;
        }

        return ReadSharedGitHubAccountAsync(uri, cancellationToken);
    }

    private static async Task<byte[]?> ReadSharedGitHubAccountAsync(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = DateTimeOffset.UtcNow;
        var maxSharedAvatars = _providerOptions.MaxSharedAvatars;
        if (_githubAccountImages.Count >= maxSharedAvatars)
        {
            foreach (var expired in _githubAccountImages.Where(item => item.Value.ExpiresAt <= now))
            {
                _githubAccountImages.TryRemove(expired);
            }

            if (_githubAccountImages.Count >= maxSharedAvatars && !_githubAccountImages.ContainsKey(uri))
            {
                return await ReadAsync(uri, null, cancellationToken).ConfigureAwait(false);
            }
        }

        var candidate = new SharedAvatar(
            now.Add(_providerOptions.SharedAvatarCacheDuration),
            new(() => ReadAsync(uri, null, CancellationToken.None)));
        var shared = _githubAccountImages.AddOrUpdate(uri, candidate,
            (_, existing) => existing.ExpiresAt > now ? existing : candidate);
        var bytes = await shared.Read.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (bytes is null)
        {
            _githubAccountImages.TryRemove(new KeyValuePair<Uri, SharedAvatar>(uri, shared));
        }

        return bytes;
    }

    private sealed record SharedAvatar(DateTimeOffset ExpiresAt, Lazy<Task<byte[]?>> Read);

    internal static Task<byte[]?> ReadGitLabAccountAsync(Uri apiBaseUri, Uri? avatarUrl, string token,
        in CancellationToken cancellationToken)
    {
        if (avatarUrl is null || !Uri.TryCreate(apiBaseUri, avatarUrl, out var imageUri) || !string.IsNullOrEmpty(imageUri.UserInfo))
        {
            return Task.FromResult<byte[]?>(null);
        }

        if (imageUri.Scheme == apiBaseUri.Scheme && imageUri.Host == apiBaseUri.Host && imageUri.Port == apiBaseUri.Port)
        {
            return ReadAsync(imageUri, token, cancellationToken);
        }

        return imageUri.Scheme == Uri.UriSchemeHttps && imageUri.IsDefaultPort
            && imageUri.Host is "www.gravatar.com" or "secure.gravatar.com" or "gravatar.com"
            ? ReadAsync(imageUri, null, cancellationToken) : Task.FromResult<byte[]?>(null);
    }

    private static bool CanReadGitHubImage(Uri? uri)
    {
        return uri is { IsAbsoluteUri: true, } && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && uri.Host is "avatars.githubusercontent.com" or "repository-images.githubusercontent.com" or "opengraph.githubassets.com";
    }

    private static async Task<Uri?> ReadGitHubCustomImageAsync(Uri apiBaseUri, NativeRepository repository, string token,
        CancellationToken cancellationToken)
    {
        var segments = repository.FullName.Split('/');
        if (segments.Length != 2)
        {
            return null;
        }

        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_providerOptions.AvatarRequestTimeout);
            var query = new JsonObject()
            {
                ["query"] = "query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) "
                    + "{ databaseId usesCustomOpenGraphImage openGraphImageUrl } }",
                ["variables"] = new JsonObject() { ["owner"] = segments[0], ["name"] = segments[1], },
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(apiBaseUri, "graphql"))
            { Content = new StringContent(query.ToJsonString(), Encoding.UTF8, "application/json"), };
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("DevAgents", "0.1"));
            using var response = await _client.SendAsync(request, deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var content = await response.Content.ReadAsStringAsync(deadline.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(content);
            return document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object
                && data.TryGetProperty("repository", out var result) && result.ValueKind == JsonValueKind.Object
                && result.TryGetProperty("databaseId", out var id) && id.ValueKind == JsonValueKind.Number
                && id.TryGetInt64(out var repositoryId) && repositoryId == repository.Id
                && result.TryGetProperty("usesCustomOpenGraphImage", out var custom) && custom.ValueKind == JsonValueKind.True
                && result.TryGetProperty("openGraphImageUrl", out var url) && url.ValueKind == JsonValueKind.String
                && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var imageUri) ? imageUri : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    internal static async Task<byte[]?> ReadGitLabAsync(Uri apiBaseUri, NativeRepository repository, string token,
        CancellationToken cancellationToken)
    {
        if (repository.AvatarUrl is null)
        {
            return null;
        }

        var id = repository.Id.ToString(CultureInfo.InvariantCulture);
        var bytes = await ReadAsync(new(apiBaseUri, $"projects/{id}/avatar"), token, cancellationToken).ConfigureAwait(false);
        if (bytes is not null)
        {
            return bytes;
        }

        if (!Uri.TryCreate(apiBaseUri, repository.AvatarUrl, out var imageUri) || imageUri.Scheme != apiBaseUri.Scheme
            || !string.Equals(imageUri.Host, apiBaseUri.Host, StringComparison.OrdinalIgnoreCase) || imageUri.Port != apiBaseUri.Port
            || !string.IsNullOrEmpty(imageUri.UserInfo))
        {
            return null;
        }

        return await ReadAsync(imageUri, token, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<byte[]?> ReadAsync(Uri uri, string? token, CancellationToken cancellationToken)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_providerOptions.AvatarRequestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (token is not null)
            {
                request.Headers.Add("PRIVATE-TOKEN", token);
            }

            var maxImageSize = _providerOptions.MaxAvatarImageBytes;
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxImageSize
                || response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
            {
                return null;
            }

            var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            await using var streamLifetime = stream.ConfigureAwait(false);
            var capacity = (int)(response.Content.Headers.ContentLength ?? 4096);
            var image = new MemoryStream(capacity);
            await using var imageLifetime = image.ConfigureAwait(false);
            var buffer = ArrayPool<byte>.Shared.Rent(8192);
            try
            {
                while (true)
                {
                    var count = await stream.ReadAsync(buffer.AsMemory(0, 8192), deadline.Token).ConfigureAwait(false);
                    if (count == 0)
                    {
                        return image.Length > 0 ? image.ToArray() : null;
                    }

                    if (image.Length + count > maxImageSize)
                    {
                        return null;
                    }

                    await image.WriteAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }
}