// -----------------------------------------------------------------------
// <copyright file="TaskVerificationOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskVerificationOutcome(
    bool Passed,
    string Summary,
    string ArtifactReference,
    string? FailureDigest = null,
    bool FromBaselineCache = false,
    IReadOnlyList<string>? VerifiedTestPaths = null,
    bool CanRepairTestBuild = false,
    bool CanRepairCodeBuild = false);