// -----------------------------------------------------------------------
// <copyright file="TaskCheckpointCommitResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskCheckpointCommitResult(
    bool HasChanges,
    string CommitSha,
    IReadOnlyList<string> ChangedFiles,
    string? FrameViolation);