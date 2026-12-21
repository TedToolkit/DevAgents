// -----------------------------------------------------------------------
// <copyright file="IManagedIssueService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Contracts.Services;

public interface IManagedIssueService
{
    Task<IReadOnlyList<ManagedIssue>> ReadAsync(RepositoryIdentity project, CancellationToken cancellationToken);

    async Task<ManagedIssue> ReadDetailAsync(RepositoryIdentity project, int issueId, CancellationToken cancellationToken)
    {
        var issues = await ReadAsync(project, cancellationToken).ConfigureAwait(false);
        return issues.Single(item => item.Id == issueId);
    }

    Task<ManagedIssue> AnalyzeAsync(RepositoryIdentity project, int issueId, string? guidance, CancellationToken cancellationToken);

    Task<IReadOnlyList<ManagedReview>> ReadReviewsAsync(RepositoryIdentity project, CancellationToken cancellationToken);

    Task<ManagedReview> ObserveReviewAsync(RepositoryIdentity project, long nativeId, int nativeNumber, Uri nativeUrl,
        string candidateRevision, CancellationToken cancellationToken);
}