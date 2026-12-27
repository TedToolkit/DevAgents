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
    string? OtherPrompt = null,
    IReadOnlyDictionary<string, ProjectSetupBranchOverride>? BranchOverrides = null)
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

    public ProjectSetupConfiguration ResolveForBranch(string branch, string defaultBranch)
    {
        if (string.IsNullOrWhiteSpace(branch)
            || string.Equals(branch, defaultBranch, StringComparison.Ordinal)
            || BranchOverrides is null
            || !BranchOverrides.TryGetValue(branch, out var branchOverride))
        {
            return this;
        }

        var script = branchOverride.OverrideVerification ? branchOverride.VerificationScript : VerificationScript;
        var verificationPrompt = branchOverride.OverrideVerification ? branchOverride.VerificationPrompt : VerificationPrompt;
        var product = ResolveCategory(ProjectContextCategory.Product, branchOverride);
        var principles = ResolveCategory(ProjectContextCategory.Principles, branchOverride);
        var architecture = ResolveCategory(ProjectContextCategory.Architecture, branchOverride);
        var testing = ResolveCategory(ProjectContextCategory.Testing, branchOverride);
        var delivery = ResolveCategory(ProjectContextCategory.Delivery, branchOverride);
        var other = ResolveCategory(ProjectContextCategory.Other, branchOverride);
        return new(
            script,
            product.Patterns,
            principles.Patterns,
            architecture.Patterns,
            testing.Patterns,
            delivery.Patterns,
            other.Patterns,
            verificationPrompt,
            product.Prompt,
            principles.Prompt,
            architecture.Prompt,
            testing.Prompt,
            delivery.Prompt,
            other.Prompt);
    }

    private (IReadOnlyList<string> Patterns, string? Prompt) ResolveCategory(ProjectContextCategory category,
        ProjectSetupBranchOverride branchOverride)
    {
        if (branchOverride.Categories is not null && branchOverride.Categories.TryGetValue(category, out var entry))
        {
            return (entry.Patterns, entry.Prompt);
        }

        return (PatternsFor(category), PromptFor(category));
    }
}