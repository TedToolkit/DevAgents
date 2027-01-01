// -----------------------------------------------------------------------
// <copyright file="IssueDefinition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record IssueDefinition(int IssueId, int Version, TaskIssueSelection Source, string Title, string Objective, string Background,
    IReadOnlyList<string> Scope, IReadOnlyList<string> Constraints, IReadOnlyList<SourceRequirement> Requirements,
    IReadOnlyList<IssueDefinitionCriterion> AcceptanceCriteria, IReadOnlyList<string> OpenQuestions,
    IssueDefinitionProvenance Provenance,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NoTaskReason = null)
{
    [JsonIgnore]
    public RequirementInventory Inventory
    {
        get
        {
            return new(Source, Requirements);
        }
    }
}