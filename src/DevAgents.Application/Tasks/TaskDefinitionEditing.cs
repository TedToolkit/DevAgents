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
            || (task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause))
        {
            throw new InvalidOperationException("Pause the Task before editing its definition.");
        }

        if (edit.Scope is null || edit.Constraints is null || edit.AcceptanceCriteria is not { Count: > 0, } criteria
            || criteria.Any(item => item is null) || !current.AcceptanceCriteria.Select(item => (item.Id, item.Kind))
                .SequenceEqual(criteria.Select(item => (item.Id, item.Kind))))
        {
            throw new InvalidDataException("Retain the existing acceptance criterion identities and source coverage.");
        }

        var definition = current with
        {
            Revision = current.Revision + 1,
            Title = edit.Title,
            Objective = edit.Objective,
            Context = edit.Context,
            Scope = edit.Scope.ToArray(),
            Constraints = edit.Constraints.ToArray(),
            AcceptanceCriteria = edit.AcceptanceCriteria.ToArray(),
            Deliverable = edit.Deliverable,
        };
        TaskProjectData.ValidateDefinition(definition);
        ValidateHumanRevision(current, definition);
        return definition;
    }

    internal static void ValidateHumanRevision(TaskDefinition previous, TaskDefinition definition)
    {
        var candidate = previous with
        {
            Revision = previous.Revision + 1,
            Title = definition.Title,
            Objective = definition.Objective,
            Context = definition.Context,
            Scope = definition.Scope,
            Constraints = definition.Constraints,
            AcceptanceCriteria = definition.AcceptanceCriteria,
            Deliverable = definition.Deliverable,
        };
        if (previous.AcceptanceCriteria.Select(item => (item.Id, item.Kind))
                .SequenceEqual(definition.AcceptanceCriteria.Select(item => (item.Id, item.Kind)))
            && VerifiedTaskAdmission.DefinitionDigest(candidate) == VerifiedTaskAdmission.DefinitionDigest(definition))
        {
            return;
        }

        throw new InvalidDataException("An owner edit must retain its planning target, dependencies and source coverage.");
    }

    internal static bool HasChanges(TaskDefinition current, TaskDefinition replacement)
    {
        return VerifiedTaskAdmission.DefinitionDigest(current) != VerifiedTaskAdmission.DefinitionDigest(
            replacement with { Revision = current.Revision, });
    }
}