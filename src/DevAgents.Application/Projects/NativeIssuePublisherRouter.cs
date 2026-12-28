// -----------------------------------------------------------------------
// <copyright file="NativeIssuePublisherRouter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Projects;

[Singleton<IIssuePublisher>]
internal sealed class NativeIssuePublisherRouter(IEnumerable<IPlatformIssuePublisher> publishers) : IIssuePublisher
{
    private readonly Dictionary<RepositoryPlatform, IPlatformIssuePublisher> _publishers =
        publishers.ToDictionary(item => item.Platform);

    public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!_publishers.TryGetValue(receipt.Scope.Project.Provider, out var publisher))
        {
            throw new IssuePublicationRejectedException(
                $"No Issue publisher is registered for {receipt.Scope.Project.Provider}.");
        }

        return publisher.PublishAsync(receipt, title, body, token, cancellationToken, labels, milestone);
    }
}