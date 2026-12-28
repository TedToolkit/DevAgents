// -----------------------------------------------------------------------
// <copyright file="ReviewProviderJsonHelper.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

namespace DevAgents.Infrastructure.Reviews;

internal static class ReviewProviderJsonHelper
{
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
            throw new InvalidOperationException(
                $"{providerName} request failed ({(int)response.StatusCode}): {TruncateError(content)}");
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