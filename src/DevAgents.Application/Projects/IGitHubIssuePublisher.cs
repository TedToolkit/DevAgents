// -----------------------------------------------------------------------
// <copyright file="IGitHubIssuePublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IGitHubIssuePublisher
{
    Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken);
}