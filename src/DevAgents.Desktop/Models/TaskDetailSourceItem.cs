// -----------------------------------------------------------------------
// <copyright file="TaskDetailSourceItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record TaskDetailSourceItem(TaskSource Source, ObservedIssue? Snapshot, RequirementInventory? Inventory,
    TaskDefinition Definition, ManagedIssue? Issue)
{
    public string Reference
    {
        get
        {
            if (Source.Definition is { } source)
            {
                return new ProjectObjectReference(ProjectObjectKind.Issue, source.IssueId).ToString();
            }

            if (Issue is not null)
            {
                return Issue.Reference;
            }

            return Snapshot is { } snapshot ? $"#{snapshot.Issue.Number}" : "";
        }
    }

    public IssueAnnotation? Annotation
    {
        get
        {
            return Source.Definition is { } reference ? Issue?.Definitions.FirstOrDefault(item => item.Version == reference.Version
                && item.Source == reference.Source)?.Provenance.Annotation : null;
        }
    }

    public IReadOnlyList<CoverageItem> Coverage
    {
        get
        {
            return Source.Coverage.Select(item => new CoverageItem(
                Inventory?.Requirements.FirstOrDefault(requirement => requirement.Id == item.RequirementId)?.Text ?? item.RequirementId,
                Definition.AcceptanceCriteria.Where(criterion => item.CriterionIds.Contains(criterion.Id)).ToArray())).ToArray();
        }
    }

    internal sealed record CoverageItem(string Requirement, IReadOnlyList<TaskCriterion> Criteria);
}