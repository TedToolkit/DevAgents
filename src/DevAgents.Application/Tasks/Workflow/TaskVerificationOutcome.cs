// -----------------------------------------------------------------------
// <copyright file="TaskVerificationOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public sealed record TaskVerificationOutcome(
    bool Passed,
    string Summary,
    string ArtifactReference,
    string? FailureDigest = null,
    bool FromBaselineCache = false);