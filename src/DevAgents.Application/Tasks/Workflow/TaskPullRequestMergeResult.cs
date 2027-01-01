// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestMergeResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskPullRequestMergeResult(
    bool Merged,
    string? MergeCommitSha,
    string? Diagnostic,
    bool HeadMismatchOrConflict = false);