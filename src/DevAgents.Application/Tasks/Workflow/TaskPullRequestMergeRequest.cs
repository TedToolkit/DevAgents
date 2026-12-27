// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestMergeRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed record TaskPullRequestMergeRequest(
    RepositoryIdentity Project,
    int PullRequestNumber,
    TaskDeliveryMode Mode,
    string ExpectedHeadSha,
    string? CommitTitle = null,
    bool DeleteRemoteBranch = false);