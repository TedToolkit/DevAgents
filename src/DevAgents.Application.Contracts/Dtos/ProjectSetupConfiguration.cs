// -----------------------------------------------------------------------
// <copyright file="ProjectSetupConfiguration.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectSetupConfiguration(
    string? VerificationScript,
    IReadOnlyList<string> Product,
    IReadOnlyList<string> Principles,
    IReadOnlyList<string> Architecture,
    IReadOnlyList<string> Testing,
    IReadOnlyList<string> Delivery,
    IReadOnlyList<string> Other,
    string? VerificationPrompt = null,
    string? ProductPrompt = null,
    string? PrinciplesPrompt = null,
    string? ArchitecturePrompt = null,
    string? TestingPrompt = null,
    string? DeliveryPrompt = null,
    string? OtherPrompt = null)
{
    public static ProjectSetupConfiguration Empty { get; } = new(null, [], [], [], [], [], []);

    public IReadOnlyList<string> PatternsFor(ProjectContextCategory category)
    {
        return category switch
        {
            ProjectContextCategory.Product => Product,
            ProjectContextCategory.Principles => Principles,
            ProjectContextCategory.Architecture => Architecture,
            ProjectContextCategory.Testing => Testing,
            ProjectContextCategory.Delivery => Delivery,
            ProjectContextCategory.Other => Other,
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
        };
    }

    public string? PromptFor(ProjectContextCategory category)
    {
        return category switch
        {
            ProjectContextCategory.Product => ProductPrompt,
            ProjectContextCategory.Principles => PrinciplesPrompt,
            ProjectContextCategory.Architecture => ArchitecturePrompt,
            ProjectContextCategory.Testing => TestingPrompt,
            ProjectContextCategory.Delivery => DeliveryPrompt,
            ProjectContextCategory.Other => OtherPrompt,
            _ => throw new ArgumentOutOfRangeException(nameof(category), category, null),
        };
    }
}