// -----------------------------------------------------------------------
// <copyright file="TaskDraftPullRequestRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed record TaskDraftPullRequestRequest(
    RepositoryIdentity Project,
    string BranchName,
    string TargetBranch,
    string Title,
    string Body,
    int? ExistingPullRequestNumber = null);