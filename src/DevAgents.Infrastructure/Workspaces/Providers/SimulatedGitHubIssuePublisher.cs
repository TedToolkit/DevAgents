// -----------------------------------------------------------------------
// <copyright file="SimulatedGitHubIssuePublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Authorization;
using DevAgents.Application.Chat;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Projects;

namespace DevAgents.Infrastructure.Workspaces.Providers;

public sealed class SimulatedGitHubIssuePublisher : IGitHubIssuePublisher
{
    private int _nextNumber = 900_000;

    public Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        if (receipt.Effect != AgentEffect.WriteRemoteIssueOrComment
            || receipt.PayloadDigest != IssuePublication.PayloadDigest(title, body))
        {
            throw new IssuePublicationRejectedException(
                "Simulated Issue publication requires approval of this exact destination and payload.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var number = Interlocked.Increment(ref _nextNumber);
        var url = new Uri(
            string.Create(CultureInfo.InvariantCulture, $"https://{ChatPublicationOptions.DRY_RUN_ISSUE_HOST}/simulated-issues/{number}"));
        var issue = new NativeIssue(
            number,
            number,
            title,
            body,
            url,
            "open",
            null,
            [],
            [],
            null,
            DateTimeOffset.UtcNow,
            new NativeAccount(0, "dry-run"));
        return Task.FromResult(issue);
    }
}