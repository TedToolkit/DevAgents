using System.Text.Json;

using TedToolkit.DevAgents.Application;

namespace TedToolkit.DevAgents.Infrastructure;

internal static class RepositoryApi
{
    public static async Task<JsonElement> GetAsync(
        HttpClient client,
        RepositoryReference repository,
        string path,
        bool isGitLab,
        CancellationToken cancellationToken)
    {
        var baseUri = repository.ApiBaseUri;
        if (!baseUri.IsAbsoluteUri || baseUri.Scheme is not ("http" or "https")
            || baseUri.UserInfo.Length > 0 || baseUri.Query.Length > 0 || baseUri.Fragment.Length > 0)
        {
            throw new ArgumentException("The API base URL must be an HTTP or HTTPS address without credentials, a query, or a fragment.");
        }

        var apiUri = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/" + path, UriKind.Absolute);
        using var request = new HttpRequestMessage(HttpMethod.Get, apiUri);
        request.Headers.UserAgent.ParseAdd("TedToolkit.DevAgents/0.1.0");
        if (!string.IsNullOrWhiteSpace(repository.CredentialVariable))
        {
            var credential = Environment.GetEnvironmentVariable(repository.CredentialVariable);
            if (string.IsNullOrWhiteSpace(credential))
            {
                throw new InvalidOperationException("The configured credential environment variable is empty or unavailable.");
            }

            if (isGitLab)
            {
                request.Headers.TryAddWithoutValidation("PRIVATE-TOKEN", credential);
            }
            else
            {
                request.Headers.Authorization = new("Bearer", credential);
            }
        }

        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var streamLifetime = stream.ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
        return document.RootElement.Clone();
    }

    public static string[] ParseProjectPath(string project, int minimumSegments, int? maximumSegments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        var segments = project.Trim().Split('/');
        if (segments.Length < minimumSegments || (maximumSegments.HasValue && segments.Length > maximumSegments.Value)
            || segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
        {
            throw new ArgumentException("Enter a complete repository path, such as owner/project or group/subgroup/project.");
        }

        return segments;
    }
}