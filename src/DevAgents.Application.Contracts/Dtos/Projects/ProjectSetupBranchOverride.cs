// -----------------------------------------------------------------------
// <copyright file="ProjectSetupBranchOverride.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectSetupBranchOverride(
    bool OverrideVerification = false,
    string? VerificationScript = null,
    string? VerificationPrompt = null,
    IReadOnlyDictionary<ProjectContextCategory, ProjectSetupCategoryOverride>? Categories = null)
{
    public bool IsEmpty
    {
        get
        {
            return !OverrideVerification && (Categories is null || Categories.Count == 0);
        }
    }
}