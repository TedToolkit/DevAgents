// -----------------------------------------------------------------------
// <copyright file="ProjectSetupBranchOverride.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectSetupBranchOverride(
    bool OverrideVerification = false,
    string? VerificationScript = null,
    string? VerificationPrompt = null,
    IReadOnlyDictionary<ProjectContextCategory, ProjectSetupCategoryOverride>? Categories = null,
    bool OverrideDeliveryArtifacts = false,
    ProjectDeliveryArtifactOptions? DeliveryArtifacts = null)
{
    public bool IsEmpty
    {
        get
        {
            return !OverrideVerification && !OverrideDeliveryArtifacts && (Categories is null || Categories.Count == 0);
        }
    }
}