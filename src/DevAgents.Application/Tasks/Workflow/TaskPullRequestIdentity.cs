// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestIdentity.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed record TaskPullRequestIdentity(
    RepositoryIdentity Project,
    int TaskId,
    string BranchName,
    string TargetBranch,
    Uri? Url);