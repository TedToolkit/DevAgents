// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditing.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static class TaskDefinitionEditing
{
    internal static TaskDefinition Apply(PreparedTask task, int expectedRevision, TaskDefinitionEdit edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var current = task.Current;
        if (current.Revision != expectedRevision)
        {
            throw new InvalidOperationException("The Task definition changed. Reopen it before editing.");
        }

        if (task.LastControlAction == TaskControlAction.Cancel
            || (task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause && current.Prerequisites.Count == 0))
        {
            throw new InvalidOperationException("Pause the Task before editing its definition.");
        }

        if (edit.Scope is null || edit.Constraints is null || edit.AcceptanceCriteria is not { } criteria
            || criteria.Any(item => item is null)
            || (!current.IsManual && criteria.Count == 0)
            || (edit.DeliveryMode is not null && !Enum.IsDefined(edit.DeliveryMode.Value)))
        {
            throw new InvalidDataException("A Task definition requires at least one valid acceptance criterion.");
        }

        var criterionIds = criteria.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var confirmationItems = edit.ClearConfirmationItems ? null : current.ConfirmationItems;
        var targetBranch = current.IsManual && !string.IsNullOrWhiteSpace(edit.TargetBranch)
            ? edit.TargetBranch.Trim()
            : current.TargetBranch;
        var kind = current.IsManual && !string.IsNullOrWhiteSpace(edit.Kind)
            ? edit.Kind.Trim()
            : current.Kind;
        var definition = current with
        {
            Revision = current.Revision + 1,
            Kind = kind,
            Title = edit.Title,
            Objective = edit.Objective,
            Context = edit.Context,
            Scope = edit.Scope.ToArray(),
            Constraints = edit.Constraints.ToArray(),
            AcceptanceCriteria = criteria.ToArray(),
            TargetBranch = targetBranch,
            Sources = PruneSources(current.Sources, criterionIds),
            Deliverable = edit.Deliverable,
            DeliveryMode = edit.DeliveryMode,
            ConfirmationItems = confirmationItems,
        };
        TaskProjectData.ValidateDefinition(definition);
        ValidateHumanRevision(current, definition);
        return definition;
    }

    internal static void ValidateHumanRevision(TaskDefinition previous, TaskDefinition definition)
    {
        var criterionIds = definition.AcceptanceCriteria.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var candidate = previous with
        {
            Revision = previous.Revision + 1,
            Kind = previous.IsManual ? definition.Kind : previous.Kind,
            Title = definition.Title,
            Objective = definition.Objective,
            Context = definition.Context,
            Scope = definition.Scope,
            Constraints = definition.Constraints,
            AcceptanceCriteria = definition.AcceptanceCriteria,
            TargetBranch = previous.IsManual ? definition.TargetBranch : previous.TargetBranch,
            Sources = PruneSources(previous.Sources, criterionIds),
            Deliverable = definition.Deliverable,
            DeliveryMode = definition.DeliveryMode,
            ConfirmationItems = definition.ConfirmationItems,
        };
        if ((definition.DeliveryMode is null || Enum.IsDefined(definition.DeliveryMode.Value))
            && VerifiedTaskAdmission.DefinitionDigest(candidate) == VerifiedTaskAdmission.DefinitionDigest(definition))
        {
            return;
        }

        throw new InvalidDataException("An owner edit must retain its planning target, dependencies and source linkage.");
    }

    private static TaskSource[] PruneSources(IReadOnlyList<TaskSource> sources, IReadOnlySet<string> criterionIds)
    {
        return sources.Select(source => source with
        {
            Coverage = source.Coverage
                .Select(coverage => coverage with
                {
                    CriterionIds = coverage.CriterionIds.Where(criterionIds.Contains).ToArray(),
                })
                .Where(coverage => coverage.CriterionIds.Count > 0)
                .ToArray(),
        }).ToArray();
    }

    internal static bool HasChanges(TaskDefinition current, TaskDefinition replacement)
    {
        return VerifiedTaskAdmission.DefinitionDigest(current) != VerifiedTaskAdmission.DefinitionDigest(
            replacement with { Revision = current.Revision, });
    }
}