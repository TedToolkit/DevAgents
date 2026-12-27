// -----------------------------------------------------------------------
// <copyright file="TaskConflictWorkspaceResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskConflictWorkspaceResult(
    string TargetCommitSha,
    string? UpstreamSummary,
    string? UpstreamDiff,
    string? CandidateDiff,
    IReadOnlyList<string> ConflictingFiles);