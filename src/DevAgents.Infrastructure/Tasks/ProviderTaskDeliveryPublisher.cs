// -----------------------------------------------------------------------
// <copyright file="ProviderTaskDeliveryPublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Tasks;

using Microsoft.Extensions.Options;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Tasks;

[Singleton<ITaskDeliveryPublisher>]
public sealed partial class ProviderTaskDeliveryPublisher(IOptions<ProviderClientOptions>? providerOptions = null)
    : ITaskDeliveryPublisher
{
    private readonly ProviderClientOptions _options = providerOptions?.Value ?? new();

    public Task<TaskDraftPullRequestResult> EnsureDraftPullRequestAsync(
        TaskDraftPullRequestRequest request, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PublishAsync(request, markReady: false, token, cancellationToken);
    }

    public Task<TaskDraftPullRequestResult> MarkPullRequestReadyAsync(
        TaskPullRequestReadyRequest request, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var draft = new TaskDraftPullRequestRequest(
            request.Identity, request.Title, request.Body, request.PullRequestNumber, request.AssignToSelf);
        return PublishAsync(draft, markReady: true, token, cancellationToken);
    }

    private async Task<TaskDraftPullRequestResult> PublishAsync(
        TaskDraftPullRequestRequest request, bool markReady, string token, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateIdentity(request.Identity);
        if (markReady && request.ExistingPullRequestNumber is not > 0)
        {
            throw Conflict("Marking a proposal ready requires a stored number.");
        }

        return request.Identity.Project.Provider switch
        {
            RepositoryPlatform.GitHub => await PublishGitHubAsync(request, markReady, token, cancellationToken).ConfigureAwait(false),
            RepositoryPlatform.GitLab => await PublishGitLabAsync(request, markReady, token, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported platform {request.Identity.Project.Provider}."),
        };
    }

    public async Task<TaskPullRequestStatusResult> GetPullRequestStatusAsync(
        RepositoryIdentity project, int pullRequestNumber, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        return project.Provider switch
        {
            RepositoryPlatform.GitHub => await GetGitHubPrStatusAsync(project, pullRequestNumber, token).ConfigureAwait(false),
            RepositoryPlatform.GitLab =>
                await GetGitLabMrStatusAsync(project, pullRequestNumber, token, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported platform {project.Provider}."),
        };
    }

    public async Task<TaskPullRequestMergeResult> MergePullRequestAsync(
        TaskPullRequestMergeRequest request, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        return request.Project.Provider switch
        {
            RepositoryPlatform.GitHub => await MergeGitHubPrAsync(request, token).ConfigureAwait(false),
            RepositoryPlatform.GitLab => await MergeGitLabMrAsync(request, token, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported platform {request.Project.Provider}."),
        };
    }

    public async Task<bool> CloseUnmergedPullRequestAsync(
        TaskPullRequestIdentity identity, int pullRequestNumber, string? comment, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ValidateIdentity(identity);
        var project = identity.Project;
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        return project.Provider switch
        {
            RepositoryPlatform.GitHub => await CloseGitHubPrAsync(identity, pullRequestNumber, comment, token).ConfigureAwait(false),
            RepositoryPlatform.GitLab =>
                await CloseGitLabMrAsync(identity, pullRequestNumber, comment, token, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Unsupported platform {project.Provider}."),
        };
    }

    public async Task DeleteRemoteBranchAsync(
        RepositoryIdentity project, string branchName, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrWhiteSpace(branchName);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        switch (project.Provider)
        {
            case RepositoryPlatform.GitHub:
                await DeleteGitHubBranchAsync(project, branchName, token).ConfigureAwait(false);
                break;

            case RepositoryPlatform.GitLab:
                await DeleteGitLabBranchAsync(project, branchName, token, cancellationToken).ConfigureAwait(false);
                break;

            default:
                throw new NotSupportedException($"Unsupported platform {project.Provider}.");
        }
    }

    public async Task<IReadOnlyList<long>> AssignSourceIssuesToSelfAsync(
        RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(issueNumbers);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        var distinct = issueNumbers.Where(id => id > 0).Distinct().ToArray();
        if (distinct.Length == 0)
        {
            return [];
        }

        return project.Provider switch
        {
            RepositoryPlatform.GitHub => await AssignGitHubIssuesToSelfAsync(project, distinct, token).ConfigureAwait(false),
            RepositoryPlatform.GitLab =>
                await AssignGitLabIssuesToSelfAsync(project, distinct, token, cancellationToken).ConfigureAwait(false),
            _ => [],
        };
    }

    public async Task UnassignSourceIssuesFromSelfAsync(
        RepositoryIdentity project, IReadOnlyList<long> issueNumbers, string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(issueNumbers);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        cancellationToken.ThrowIfCancellationRequested();

        var distinct = issueNumbers.Where(id => id > 0).Distinct().ToArray();
        if (distinct.Length == 0)
        {
            return;
        }

        switch (project.Provider)
        {
            case RepositoryPlatform.GitHub:
                await UnassignGitHubIssuesFromSelfAsync(project, distinct, token).ConfigureAwait(false);
                break;

            case RepositoryPlatform.GitLab:
                await UnassignGitLabIssuesFromSelfAsync(project, distinct, token, cancellationToken).ConfigureAwait(false);
                break;
        }
    }
}