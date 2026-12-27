// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Net;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;

using Microsoft.Extensions.Options;

using NGitLab;
using NGitLab.Models;

using Octokit;
using Octokit.Internal;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskDeliveryPublisher>]
public sealed class ProviderTaskDeliveryPublisher(IOptions<ProviderClientOptions>? providerOptions = null)
    : ITaskDeliveryPublisher
{
    private readonly ProviderClientOptions _options = providerOptions?.Value ?? new();

    public async Task<TaskDraftPullRequestResult> EnsureDraftPullRequestAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        return request.Project.Provider switch
        {
            RepositoryPlatform.GitHub => await EnsureGitHubDraftPrAsync(request, token).ConfigureAwait(false),
            RepositoryPlatform.GitLab => await EnsureGitLabDraftMrAsync(request, token, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported platform {request.Project.Provider}."),
        };
    }

    private async Task<TaskDraftPullRequestResult> EnsureGitHubDraftPrAsync(
        TaskDraftPullRequestRequest request, string token)
    {
        using var adapter = new HttpClientAdapter(() => new SocketsHttpHandler()
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AutomaticDecompression = DecompressionMethods.All,
        });
        adapter.SetRequestTimeout(_options.GitHubApiTimeout);
        var connection = new Connection(
            new ProductHeaderValue("DevAgents"),
            request.Project.ApiBaseUri,
            new InMemoryCredentialStore(new Credentials(token)),
            adapter,
            new SimpleJsonSerializer());
        var client = new GitHubClient(connection);
        var repoId = request.Project.RepositoryId;

        PullRequest? existing = null;
        if (request.ExistingPullRequestNumber is { } existingNumber and > 0)
        {
            existing = await client.PullRequest.Get(repoId, existingNumber).ConfigureAwait(false);
        }
        else
        {
            var repo = await client.Repository.Get(repoId).ConfigureAwait(false);
            var openPrs = await client.PullRequest.GetAllForRepository(
                repoId,
                new PullRequestRequest()
                {
                    State = ItemStateFilter.Open,
                    Head = $"{repo.Owner.Login}:{request.BranchName}",
                }).ConfigureAwait(false);
            existing = openPrs.Count > 0 ? openPrs[0] : null;
        }

        if (existing is not null)
        {
            var updated = await client.PullRequest.Update(
                repoId,
                existing.Number,
                new PullRequestUpdate()
                {
                    Title = request.Title,
                    Body = request.Body,
                }).ConfigureAwait(false);
            return new(updated.Number, new Uri(updated.HtmlUrl), updated.Draft, updated.State.StringValue);
        }

        var created = await client.PullRequest.Create(
            repoId,
            new NewPullRequest(request.Title, request.BranchName, request.TargetBranch)
            {
                Body = request.Body,
                Draft = true,
            }).ConfigureAwait(false);
        return new(created.Number, new Uri(created.HtmlUrl), created.Draft, created.State.StringValue);
    }

    private static async Task<TaskDraftPullRequestResult> EnsureGitLabDraftMrAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
    {
        var server = new Uri(request.Project.ApiBaseUri.GetLeftPart(UriPartial.Authority)).ToString();
        var client = new GitLabClient(server, token);
        var mrClient = client.GetMergeRequest((int)request.Project.RepositoryId);
        var draftTitle = request.Title.StartsWith("Draft:", StringComparison.OrdinalIgnoreCase)
            ? request.Title
            : $"Draft: {request.Title}";

        if (request.ExistingPullRequestNumber is { } existingIid and > 0)
        {
            var updated = await Task.Run(
                () => mrClient.Update(existingIid, new MergeRequestUpdate()
                {
                    Title = draftTitle,
                    Description = request.Body,
                }),
                cancellationToken).ConfigureAwait(false);
            return new((int)updated.Iid, new Uri(updated.WebUrl), updated.Draft, updated.State);
        }

        var created = await Task.Run(
            () => mrClient.Create(new MergeRequestCreate()
            {
                SourceBranch = request.BranchName,
                TargetBranch = request.TargetBranch,
                Title = draftTitle,
                Description = request.Body,
            }),
            cancellationToken).ConfigureAwait(false);
        return new((int)created.Iid, new Uri(created.WebUrl), created.Draft, created.State);
    }
}