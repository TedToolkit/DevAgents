// -----------------------------------------------------------------------
// <copyright file="GitLabRepositoryProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Repositories;

using Microsoft.Extensions.Options;

using NGitLab;
using NGitLab.Models;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure;

[Singleton<IRepositoryProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitLabRepositoryProvider(IOptions<ProviderClientOptions>? providerOptions = null) : IRepositoryProvider
{
    private readonly ProviderClientOptions _providerOptions = providerOptions?.Value ?? new();

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitLab;
        }
    }

    public async Task<RepositorySnapshot> InspectAsync(RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var (client, path) = Connect(repository, _providerOptions.GitLabApiTimeout);
        try
        {
            var result = await client.Projects.GetByNamespacedPathAsync(path, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new(result.PathWithNamespace, result.DefaultBranch ?? "", new Uri(result.WebUrl));
        }
        catch (GitLabException exception)
        {
            throw new HttpRequestException(exception.Message, exception, exception.StatusCode);
        }
    }

    public async Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var (client, path) = Connect(repository, _providerOptions.GitLabApiTimeout);
        try
        {
            var project = await client.Projects.GetByNamespacedPathAsync(path, cancellationToken: cancellationToken).ConfigureAwait(false);
            var issues = new List<RepositoryIssue>();
            await foreach (var issue in client.Issues.ForProjectAsync(project.Id).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                issues.Add(ReadIssue(issue));
            }

            return issues;
        }
        catch (GitLabException exception)
        {
            throw new HttpRequestException(exception.Message, exception, exception.StatusCode);
        }
    }

    internal static async Task<RepositoryIssue> CreateIssueAsync(
        RepositoryReference repository, string title, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository.CredentialVariable);
        var (client, path) = Connect(repository, new ProviderClientOptions().GitLabApiTimeout);
        try
        {
            var project = await client.Projects.GetByNamespacedPathAsync(path, cancellationToken: cancellationToken).ConfigureAwait(false);
            var request = new IssueCreate() { ProjectId = project.Id, Title = title, Description = body, };
            var issue = await client.Issues.CreateAsync(request, cancellationToken).ConfigureAwait(false);
            return ReadIssue(issue);
        }
        catch (GitLabException exception)
        {
            throw new HttpRequestException(exception.Message, exception, exception.StatusCode);
        }
    }

    private static (GitLabClient Client, string ProjectPath) Connect(RepositoryReference repository, in TimeSpan timeout)
    {
        var token = RepositoryConnection.ReadCredential(repository);
        var path = string.Join('/', RepositoryConnection.ParseProjectPath(repository.Project, 2));
        var options = RequestOptions.Default;
        options.HttpClientTimeout = timeout;
        var server = repository.ApiBaseUri.AbsoluteUri.TrimEnd('/');
        var client = token is null ? new GitLabClient(server, options) : new GitLabClient(server, token, options);
        return (client, path);
    }

    private static RepositoryIssue ReadIssue(Issue issue)
    {
        return new(checked((int)issue.IssueId), issue.Title, issue.Description ?? "",
            string.Equals(issue.State, nameof(IssueState.closed), StringComparison.OrdinalIgnoreCase), new Uri(issue.WebUrl));
    }
}