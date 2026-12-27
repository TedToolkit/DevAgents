// -----------------------------------------------------------------------
// <copyright file="TaskBranchRebaseResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskBranchRebaseResult(
    bool Succeeded,
    string HeadCommitSha,
    IReadOnlyList<string> ConflictingFiles,
    string? UpstreamSummary = null,
    string? UpstreamDiff = null,
    string? ErrorMessage = null);