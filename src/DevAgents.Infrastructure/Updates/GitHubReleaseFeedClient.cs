// -----------------------------------------------------------------------
// <copyright file="GitHubReleaseFeedClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Updates;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Updates;

[Singleton<IReleaseFeedClient>]
public sealed class GitHubReleaseFeedClient : IReleaseFeedClient, IDisposable
{
    private readonly UpdateFeedOptions _options;

    private readonly HttpClient _http;

    private readonly bool _ownsHttp;

    public GitHubReleaseFeedClient(UpdateFeedOptions options)
        : this(options, CreateDefaultClient(), true)
    {
    }

    internal GitHubReleaseFeedClient(UpdateFeedOptions options, HttpClient http, bool ownsHttp = false)
    {
        _options = options;
        _http = http;
        _ownsHttp = ownsHttp;
    }

    public async Task<ReleaseFeedResponse> ListReleasesAsync(Uri listingUri, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(listingUri);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.RequestTimeout);
            using var response = await SendWithRedirectsAsync(
                listingUri,
                "application/vnd.github+json",
                HttpCompletionOption.ResponseContentRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return ReleaseFeedResponse.NotFound();
            }

            if (!response.IsSuccessStatusCode)
            {
                return ReleaseFeedResponse.Failed(DescribeHttpFailure(response.StatusCode));
            }

            var bytes = await ReadBoundedBytesAsync(
                response, _options.EffectiveMaxListingBytes, _options.EffectiveStreamBufferBytes, timeoutCts.Token)
                .ConfigureAwait(false);
            var payloads = JsonSerializer.Deserialize(bytes, GitHubReleasesJsonContext.Default.GitHubApiReleasePayloadArray);
            if (payloads is null)
            {
                return ReleaseFeedResponse.Failed("Release feed returned an empty payload.");
            }

            var mapped = payloads
                .Select(payload => new GitHubReleaseRecord(
                    payload.TagName,
                    payload.HtmlUrl is { } html && IsAllowedUri(html) ? html : null,
                    payload.Draft,
                    payload.Prerelease,
                    payload.Assets
                        ?.Where(asset => !string.IsNullOrWhiteSpace(asset.Name)
                            && asset.BrowserDownloadUrl is { } download && IsAllowedUri(download))
                        .Select(asset => new GitHubReleaseAssetRecord(
                            asset.Name!,
                            asset.BrowserDownloadUrl!,
                            asset.Size))
                        .ToArray(),
                    payload.Body))
                .ToArray();

            return ReleaseFeedResponse.Success(mapped);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ReleaseFeedResponse.Failed("Timed out while checking GitHub Releases.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException or IOException)
        {
            return ReleaseFeedResponse.Failed(exception.Message);
        }
    }

    public async Task<string> ReadAssetTextAsync(GitHubReleaseAssetRecord asset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        using var response = await SendWithRedirectsAsync(
            asset.DownloadUri,
            "application/octet-stream",
            HttpCompletionOption.ResponseContentRead,
            cancellationToken).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(DescribeHttpFailure(response.StatusCode), null, response.StatusCode);
        }

        var bytes = await ReadBoundedBytesAsync(
            response, _options.EffectiveMaxTextBytes, _options.EffectiveStreamBufferBytes, cancellationToken)
            .ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    public async Task<string> DownloadAssetAsync(
        GitHubReleaseAssetRecord asset,
        string destinationPath,
        Action<int>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullDestination = Path.GetFullPath(destinationPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullDestination)!);
        var partial = fullDestination + ".partial";
        try
        {
            using var response = await SendWithRedirectsAsync(
                asset.DownloadUri,
                "application/octet-stream",
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(DescribeHttpFailure(response.StatusCode), null, response.StatusCode);
            }

            var totalLength = response.Content.Headers.ContentLength ?? (asset.Size > 0 ? asset.Size : -1L);
            if (totalLength > _options.EffectiveMaxDownloadBytes)
            {
                throw new IOException("Release asset exceeds the maximum supported download size.");
            }

            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var network = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using (network.ConfigureAwait(false))
            {
                var fileBufferBytes = _options.EffectiveFileBufferBytes;
                var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, fileBufferBytes, true);
                await using (file.ConfigureAwait(false))
                {
                    var buffer = new byte[fileBufferBytes];
                    var readTotal = 0L;
                    var lastPercent = -1;
                    while (true)
                    {
                        var read = await network.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        readTotal += read;
                        if (readTotal > _options.EffectiveMaxDownloadBytes)
                        {
                            throw new IOException("Release asset exceeded the maximum supported download size.");
                        }

                        hasher.AppendData(buffer, 0, read);
                        await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);

                        if (progress is not null && totalLength > 0)
                        {
                            var percent = (int)Math.Clamp(readTotal * 100L / totalLength, 0, 99);
                            if (percent != lastPercent)
                            {
                                lastPercent = percent;
                                progress(percent);
                            }
                        }
                    }

                    await file.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            progress?.Invoke(100);
            File.Move(partial, fullDestination, true);
            return Convert.ToHexStringLower(hasher.GetHashAndReset());
        }
        finally
        {
            if (File.Exists(partial))
            {
                try
                {
                    File.Delete(partial);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of interrupted partial downloads.
                }
                catch (UnauthorizedAccessException)
                {
                    // Best-effort cleanup of interrupted partial downloads.
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_ownsHttp)
        {
            return;
        }

        _http.Dispose();
    }

    private async Task<HttpResponseMessage> SendWithRedirectsAsync(
        Uri initialUri,
        string accept,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var currentUri = initialUri;
        for (var redirect = 0; redirect <= _options.EffectiveMaxRedirects; redirect++)
        {
            if (!IsAllowedUri(currentUri))
            {
                throw new InvalidOperationException("Update requests require HTTPS (or loopback for local testing).");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            request.Headers.UserAgent.Add(
                new ProductInfoHeaderValue("DevAgents", SanitizeProductVersion(_options.CurrentVersion)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));

            var response = await _http.SendAsync(request, completionOption, cancellationToken).ConfigureAwait(false);
            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new HttpRequestException("Redirect response did not include a Location header.");
            }

            currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
        }

        throw new HttpRequestException("Too many redirects while downloading update.");
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
    }

    private static bool IsAllowedUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri)
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && uri.IsLoopback;
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(
        HttpResponseMessage response, long maxBytes, int streamBufferBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength is { } contentLength && contentLength > maxBytes)
        {
            throw new IOException("Release response exceeded the allowed size limit.");
        }

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var memory = new MemoryStream();
            await using (memory.ConfigureAwait(false))
            {
                var buffer = new byte[streamBufferBytes];
                var total = 0L;
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    total += read;
                    if (total > maxBytes)
                    {
                        throw new IOException("Release response exceeded the allowed size limit.");
                    }

                    await memory.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                return memory.ToArray();
            }
        }
    }

    private static string DescribeHttpFailure(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.NotFound => "The release or asset was not found on GitHub.",
            _ => $"GitHub Releases returned HTTP {(int)statusCode} ({statusCode}).",
        };
    }

    private static string SanitizeProductVersion(string version)
    {
        var cleaned = new string([.. version.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'),]);
        return string.IsNullOrWhiteSpace(cleaned) ? "0.1.0" : cleaned;
    }

    private static HttpClient CreateDefaultClient()
    {
        var handler = new HttpClientHandler() { AllowAutoRedirect = false, CheckCertificateRevocationList = true, };
        try
        {
            var client = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan, };
            handler = null;
            return client;
        }
        finally
        {
            handler?.Dispose();
        }
    }
}