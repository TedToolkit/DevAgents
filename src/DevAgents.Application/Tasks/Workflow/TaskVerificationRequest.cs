// -----------------------------------------------------------------------
// <copyright file="TaskVerificationRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

public sealed record TaskVerificationRequest(
    Guid ProjectStateId,
    string WorktreePath,
    string BaseCommitSha,
    string CandidateCommitSha,
    TaskWorkflowProfile Profile,
    IReadOnlyList<string>? AllowedPaths,
    string? VerificationScriptPath,
    string? VerificationScriptBlobSha,
    bool RunScript,
    bool IsBaselineCheck = false,
    bool ExpectBehavioralFailure = false);