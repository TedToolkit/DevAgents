// -----------------------------------------------------------------------
// <copyright file="IssueDefinitionPlanning.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Issues;

namespace DevAgents.Application.Tasks;

internal static class IssueDefinitionPlanning
{
    internal static IssueDefinitionReference Reference(IssueDefinition definition)
    {
        return new(definition.IssueId, definition.Version, definition.Source, IssueDefinitionAnalysis.Digest(definition),
            definition.NoTaskReason is not null);
    }

    internal static bool ValidReference(IssueDefinitionReference definition, TaskIssueSelection source)
    {
        return definition is { IssueId: > 0, Version: > 0, Digest.Length: 64, } && definition.Source == source
            && definition.Digest.All(Uri.IsHexDigit);
    }

    internal static bool SameRequirements(RequirementInventory inventory, IssueDefinition definition)
    {
        return inventory.Source == definition.Source && inventory.Requirements.Count == definition.Requirements.Count
            && inventory.Requirements.All(definition.Requirements.Contains);
    }
}