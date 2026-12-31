// -----------------------------------------------------------------------
// <copyright file="TaskVerificationRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    bool ExpectBehavioralFailure = false,
    string? DeliveryArtifactsDirectory = null,
    bool IsSliceCheck = false,
    IReadOnlyList<string>? RedRepairPaths = null,
    IReadOnlyList<string>? CodeRepairPaths = null);