// -----------------------------------------------------------------------
// <copyright file="IssueRequirementItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record IssueRequirementItem(SourceRequirement Requirement, IReadOnlyList<IssueDefinitionCriterion> Criteria)
{
    public string Reference
    {
        get
        {
            return Requirement.Id.Length > 12 ? Requirement.Id[..12] : Requirement.Id;
        }
    }

    public string KindText
    {
        get
        {
            return Requirement.Kind == TaskCriterionKind.Frame ? Localization.Tasks.FrameCriteria : Localization.Tasks.OutcomeCriteria;
        }
    }
}