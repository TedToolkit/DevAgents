// -----------------------------------------------------------------------
// <copyright file="TaskRevisionPreview.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Chat;

internal static class TaskRevisionPreview
{
    internal static string Markdown(TaskDefinition definition, IReadOnlyDictionary<int, Guid>? legacyTaskIds = null)
    {
        var criteria = string.Join("\n", definition.AcceptanceCriteria.Select(item =>
            $"- {item.Id} ({item.Kind}): {item.Outcome}\n  Proof: {item.Proof}"));
        var sources = string.Join("\n", definition.Sources.Select(source =>
            $"- Issue {source.Source.IssueId} ({source.Source.Revision})\n"
            + string.Join("\n", source.Coverage.Select(item => $"  - {item.RequirementId}: {string.Join(", ", item.CriterionIds)}"))));
        var prerequisites = string.Join("\n", definition.Prerequisites.Select(item =>
            $"- {PrerequisiteReference(item, legacyTaskIds)} ({item.TargetBranch}): {item.RequiredOutcome}"));
        return $"""
            Definition revision: {definition.Revision}
            Kind: {definition.Kind}
            Target branch: {definition.TargetBranch}
            Planning commit: {definition.PlanningRevision}

            ## Objective
            {definition.Objective}

            ## Context
            {definition.Context}

            ## Scope
            {Bullets(definition.Scope)}

            ## Constraints
            {Bullets(definition.Constraints)}

            ## Acceptance criteria
            {criteria}

            ## Source coverage
            {sources}

            ## Prerequisites
            {prerequisites}

            ## Deliverable
            {definition.Deliverable}
            """;
    }

    private static string? PrerequisiteReference(TaskPrerequisite item, IReadOnlyDictionary<int, Guid>? legacyTaskIds)
    {
        if (item.TaskId is not { } id)
        {
            return item.ExternalIssue;
        }

        return legacyTaskIds is null ? new ProjectObjectReference(ProjectObjectKind.Task, id).ToString() : legacyTaskIds[id].ToString();
    }

    private static string Bullets(IEnumerable<string> items)
    {
        return string.Join("\n", items.Select(item => $"- {item}"));
    }
}