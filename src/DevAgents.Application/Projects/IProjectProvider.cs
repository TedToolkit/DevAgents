// -----------------------------------------------------------------------
// <copyright file="IProjectProvider.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IProjectProvider
{
    RepositoryPlatform Platform { get; }

    Task<NativeAccount> VerifyAccountAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken);

    Task<byte[]?> ReadAccountAvatarAsync(Uri apiBaseUri, NativeAccount account, string token, in CancellationToken cancellationToken)
    {
        return Task.FromResult<byte[]?>(null);
    }

#pragma warning disable RCS1231 // Asynchronous implementations cannot use in parameters.
    Task<IReadOnlyList<string>> ListProjectGroupsAsync(Uri apiBaseUri, string token, CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<string>>([]);
    }

    Task EnsureDefaultBranchAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Default branch selection is unavailable.");
    }

    Task<NativeRepository> CreateRepositoryAsync(Uri apiBaseUri, ProjectLaunchPlan plan, string token,
        CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Repository creation is unavailable.");
    }
#pragma warning restore RCS1231

    Task<NativeRepository> FindRepositoryAsync(Uri apiBaseUri, string fullName, string token, CancellationToken cancellationToken);

    Task<NativeRepository> GetRepositoryAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken);

    Task<byte[]?> ReadGroupAvatarAsync(Uri apiBaseUri, string groupPath, string token, in CancellationToken cancellationToken)
    {
        return Task.FromResult<byte[]?>(null);
    }

    Task<byte[]?> ReadAvatarAsync(Uri apiBaseUri, NativeRepository repository, string token, in CancellationToken cancellationToken)
    {
        return Task.FromResult<byte[]?>(null);
    }

    Task<string> GetTargetRevisionAsync(Uri apiBaseUri, long id, string branch, string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<NativeIssue>> ListIssuesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<NativeIssueComment>> ListIssueCommentsAsync(Uri apiBaseUri, long id, int issueNumber, string token,
        in CancellationToken cancellationToken)
    {
        throw new NotSupportedException("Issue discussion is unavailable from this provider.");
    }

    async IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamIssuesAsync(Uri apiBaseUri, long id, string token,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var issues = await ListIssuesAsync(apiBaseUri, id, token, cancellationToken).ConfigureAwait(false);
        if (issues.Count > 0)
        {
            yield return issues;
        }
    }

    async IAsyncEnumerable<IReadOnlyList<NativeIssue>> StreamOpenIssuesAsync(Uri apiBaseUri, long id, string token,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var batch in StreamIssuesAsync(apiBaseUri, id, token, cancellationToken).ConfigureAwait(false))
        {
            var open = batch.Where(issue => issue.IsOpen).ToArray();
            if (open.Length > 0)
            {
                yield return open;
            }
        }
    }

    Task<IssueChoices> ListChoicesAsync(Uri apiBaseUri, long id, string token, CancellationToken cancellationToken);

    Task<IReadOnlyList<NativePullRequest>> ListPullRequestsAsync(Uri apiBaseUri, long id, string token,
        in CancellationToken cancellationToken)
    {
        return Task.FromResult<IReadOnlyList<NativePullRequest>>([]);
    }

    async IAsyncEnumerable<IReadOnlyList<NativePullRequest>> StreamOpenPullRequestsAsync(Uri apiBaseUri, long id, string token,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var pullRequests = await ListPullRequestsAsync(apiBaseUri, id, token, cancellationToken).ConfigureAwait(false);
        var open = pullRequests.Where(item => item.IsOpen).ToArray();
        if (open.Length > 0)
        {
            yield return open;
        }
    }
}