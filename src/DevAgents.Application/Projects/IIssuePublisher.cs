// -----------------------------------------------------------------------
// <copyright file="IIssuePublisher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Authorization;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Projects;

public interface IIssuePublisher
{
    Task<NativeIssue> PublishAsync(OwnerApprovalReceipt receipt, string title, string body, string token,
        CancellationToken cancellationToken, IReadOnlyList<string>? labels = null, NativeMilestone? milestone = null);
}