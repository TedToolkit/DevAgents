// -----------------------------------------------------------------------
// <copyright file="GitHubRepositoryProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Repositories;

using Microsoft.Extensions.Options;

using Octokit;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure;

[Singleton<IRepositoryProvider>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class GitHubRepositoryProvider(IOptions<ProviderClientOptions>? providerOptions = null) : IRepositoryProvider
{
    private readonly ProviderClientOptions _providerOptions = providerOptions?.Value ?? new();

    public RepositoryPlatform Platform
    {
        get
        {
            return RepositoryPlatform.GitHub;
        }
    }

    public async Task<RepositorySnapshot> InspectAsync(
        Application.Contracts.Dtos.RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var (client, owner, name) = Connect(repository);
        try
        {
            var result = await client.Repository.Get(owner, name).WaitAsync(cancellationToken).ConfigureAwait(false);
            return new(result.FullName, result.DefaultBranch ?? "", new Uri(result.HtmlUrl));
        }
        catch (ApiException exception)
        {
            throw new HttpRequestException(exception.Message, exception, exception.StatusCode);
        }
    }

    public async Task<IReadOnlyList<RepositoryIssue>> ListIssuesAsync(
        Application.Contracts.Dtos.RepositoryReference repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var (client, owner, name) = Connect(repository);
        try
        {
            var request = new RepositoryIssueRequest() { State = ItemStateFilter.All, };
            var issues = await client.Issue.GetAllForRepository(owner, name, request).WaitAsync(cancellationToken).ConfigureAwait(false);
            return issues.Where(issue => issue.PullRequest is null).Select(ReadIssue).ToArray();
        }
        catch (ApiException exception)
        {
            throw new HttpRequestException(exception.Message, exception, exception.StatusCode);
        }
    }

    private (GitHubClient Client, string Owner, string Name) Connect(Application.Contracts.Dtos.RepositoryReference repository)
    {
        var token = RepositoryConnection.ReadCredential(repository);
        var segments = RepositoryConnection.ParseProjectPath(repository.Project, 2, 2);
        var client = new GitHubClient(new Connection(new ProductHeaderValue("DevAgents"), repository.ApiBaseUri));
        client.SetRequestTimeout(_providerOptions.GitHubRepositoryTimeout);
        if (token is not null)
        {
            client.Credentials = new(token);
        }

        return (client, segments[0], segments[1]);
    }

    private static RepositoryIssue ReadIssue(Issue issue)
    {
        return new(issue.Number, issue.Title, issue.Body ?? "", issue.State.Value == ItemState.Closed, new Uri(issue.HtmlUrl));
    }
}