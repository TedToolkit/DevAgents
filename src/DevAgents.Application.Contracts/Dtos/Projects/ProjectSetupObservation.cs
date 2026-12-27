// -----------------------------------------------------------------------
// <copyright file="ProjectSetupObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectSetupObservation(
    string Branch,
    string? Revision,
    bool RevisionAvailable,
    bool HasSavedConfiguration,
    ProjectSetupConfiguration Configuration,
    string? VerificationScriptPath,
    bool VerificationScriptPresent,
    string? VerificationScriptBlobSha,
    IReadOnlyList<ProjectContextCategoryObservation> Categories,
    string ContextMapPreview,
    string ContextDigest,
    string? DefaultBranch = null,
    IReadOnlyList<string>? AvailableBranches = null);