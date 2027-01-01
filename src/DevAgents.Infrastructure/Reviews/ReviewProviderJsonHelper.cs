// -----------------------------------------------------------------------
// <copyright file="ReviewProviderJsonHelper.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Projects;

namespace DevAgents.Infrastructure.Reviews;

internal static class ReviewProviderJsonHelper
{
    private const int MAX_FILE_PATCH_CHARS = 120_000;

    private const int PAGE_SIZE = 100;

    private const int MAX_FILE_PAGES = 10;

    public static async Task<IReadOnlyList<ReviewDiffFile>> ReadDiffFilesAsync(Uri apiBaseUri, string path,
        Func<Uri, Task<JsonDocument>> getPage, Func<JsonElement, ReviewDiffFile?> parseFile)
    {
        var files = new List<ReviewDiffFile>();
        for (var page = 1; page <= MAX_FILE_PAGES; page++)
        {
            var uri = BuildApiUri(apiBaseUri, $"{path}?per_page={PAGE_SIZE}&page={page}");
            using var doc = await getPage(uri).ConfigureAwait(false);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                break;
            }

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (parseFile(item) is not { } file)
                {
                    continue;
                }

                files.Add(file.UnifiedDiff.Length <= MAX_FILE_PATCH_CHARS ? file : file with
                {
                    UnifiedDiff = file.UnifiedDiff[..MAX_FILE_PATCH_CHARS],
                    IsTruncated = true,
                    Notice = "Diff truncated because the file patch exceeds the display limit.",
                });
            }

            if (doc.RootElement.GetArrayLength() < PAGE_SIZE)
            {
                break;
            }
        }

        return files;
    }

    public static async Task<JsonDocument> GetJsonAsync(
        HttpClient httpClient,
        HttpRequestMessage request,
        string providerName,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var reason = $"{providerName} request failed ({(int)response.StatusCode}): {TruncateError(content)}";
            if (request.Method == HttpMethod.Get && (int)response.StatusCode is 408 or 429 or >= 500 and <= 599)
            {
                var retry = response.Headers.RetryAfter;
                throw new ProviderReadException(reason, false, true, retry?.Date ?? DateTimeOffset.UtcNow + retry?.Delta);
            }

            throw new InvalidOperationException(reason);
        }

        return JsonDocument.Parse(content);
    }

    public static Uri BuildApiUri(Uri apiBaseUri, string relativePath)
    {
        var baseStr = apiBaseUri.AbsoluteUri.TrimEnd('/');
        return new($"{baseStr}/{relativePath.TrimStart('/')}", UriKind.Absolute);
    }

    public static bool TryGetPropertyPath(in JsonElement element, out JsonElement target, params string[] path)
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

    public static string? ReadString(in JsonElement element, params string[] path)
    {
        return TryGetPropertyPath(element, out var target, path) && target.ValueKind == JsonValueKind.String
            ? target.GetString()
            : null;
    }

    public static int ReadInt(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetInt32(out var value) ? value : 0;
    }

    public static int? ReadNullableInt(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetInt32(out var value) ? value : null;
    }

    public static bool ReadBool(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.ValueKind == JsonValueKind.True;
    }

    public static DateTimeOffset? ReadDateTimeOffset(in JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var target) && target.TryGetDateTimeOffset(out var value) ? value : null;
    }

    public static string TruncateError(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 300 ? trimmed : trimmed[..300];
    }
}