// -----------------------------------------------------------------------
// <copyright file="TaskDefinitionEditing.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Agents.Evaluators;
using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static class TaskDefinitionEditing
{
    internal static TaskDefinition Apply(PreparedTask task, int expectedRevision, TaskDefinitionEdit edit,
        bool preserveRevision = false)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var current = task.Current;
        if (current.Revision != expectedRevision)
        {
            throw new InvalidOperationException("The Task definition changed. Reopen it before editing.");
        }

        if (task.IsDone)
        {
            throw new InvalidOperationException("Completed Tasks cannot be edited.");
        }

        if (task.LastControlAction == TaskControlAction.Cancel
            || (task.QueueOrder is not null && task.LastControlAction != TaskControlAction.Pause
                && current.Prerequisites.Count == 0 && current.ConfirmationItems is not { Count: > 0, }))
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
        var targetBranch = current.IsManual && !string.IsNullOrWhiteSpace(edit.TargetBranch)
            ? edit.TargetBranch.Trim()
            : current.TargetBranch;
        var kind = current.IsManual && !string.IsNullOrWhiteSpace(edit.Kind)
            ? edit.Kind.Trim()
            : current.Kind;
        var prunedSources = PruneSources(current.Sources, criterionIds);
        var sources = ResolveSources(prunedSources, edit);
        var prerequisites = ResolvePrerequisites(current.Prerequisites, edit);
        var worktreeBranch = current.WorktreeBranch;
        if (edit.UpdateWorktreeBranch)
        {
            worktreeBranch = string.IsNullOrWhiteSpace(edit.WorktreeBranch) ? null : edit.WorktreeBranch.Trim();
        }

        var candidateWithoutConfirmations = current with
        {
            Revision = preserveRevision ? current.Revision : current.Revision + 1,
            Kind = kind,
            Title = edit.Title,
            Objective = edit.Objective,
            Context = WithOwnerAnswers(current, edit),
            Scope = edit.Scope.ToArray(),
            Constraints = edit.Constraints.ToArray(),
            AcceptanceCriteria = criteria.ToArray(),
            TargetBranch = targetBranch,
            Sources = sources,
            Prerequisites = prerequisites,
            Deliverable = edit.Deliverable,
            DeliveryMode = edit.DeliveryMode,
            RequireDeliveryApproval = edit.UpdateDeliveryApproval && task.FrozenDeliveryApproval is null
                ? edit.RequireDeliveryApproval
                : current.RequireDeliveryApproval,
            ConfirmationItems = null,
            WorktreeBranch = worktreeBranch,
        };
        var confirmationItems = ResolveConfirmationItems(current, edit, candidateWithoutConfirmations);
        var definition = candidateWithoutConfirmations with { ConfirmationItems = confirmationItems, };
        TaskProjectData.ValidateDefinition(definition);
        ValidateHumanRevision(current, definition, preserveRevision);
        return definition;
    }

    private static string WithOwnerAnswers(TaskDefinition current, TaskDefinitionEdit edit)
    {
        if (edit.ConfirmationAnswers is not { } answers)
        {
            return edit.Context;
        }

        if (current.ConfirmationItems is not { Count: > 0, } questions || edit.ConfirmationItems is null
            || !questions.SequenceEqual(edit.ConfirmationItems) || edit.ClearConfirmationItems
            || answers.Count != questions.Count || answers.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException("Answer all current Task questions before validating.");
        }

        var decisions = string.Join("\n", questions.Select((question, i) =>
            $"- {question.Question.Trim()}\n  Owner answer: {answers[i].Trim()}"));
        var section = $"Owner decisions\n{decisions}";
        return edit.Context.EndsWith(section, StringComparison.Ordinal) ? edit.Context : $"{edit.Context}\n\n{section}".Trim();
    }

    private static TaskConfirmationItem[]? ResolveConfirmationItems(
        TaskDefinition current,
        TaskDefinitionEdit edit,
        TaskDefinition candidateWithoutConfirmations)
    {
        if (edit.ClearConfirmationItems)
        {
            return null;
        }

        if (!edit.UpdateConfirmationItems)
        {
            return current.ConfirmationItems is { Count: > 0, } existing ? existing.ToArray() : null;
        }

        var deterministic = TaskCompletenessEvaluator.EvaluateDeterministic(candidateWithoutConfirmations).Issues;
        var deterministicQuestions = deterministic.Select(item => item.Question).ToHashSet(StringComparer.Ordinal);
        var templateQuestions = TaskCompletenessEvaluator.EvaluateDeterministic(
            new TaskDefinition(1, "Development", "", "", "", [], [], [], "", "", [], [], "", IsManual: true)).Issues
            .Select(item => item.Question)
            .ToHashSet(StringComparer.Ordinal);
        templateQuestions.Add("Every acceptance criterion requires both an observable outcome and a proof obligation.");

        var merged = new List<TaskConfirmationItem>();
        var seen = new HashSet<(string Area, string Question)>();
        foreach (var item in edit.ConfirmationItems ?? [])
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Question))
            {
                continue;
            }

            if (templateQuestions.Contains(item.Question) && !deterministicQuestions.Contains(item.Question))
            {
                continue;
            }

            var area = item.AffectedArea ?? "";
            if (seen.Add((area, item.Question)))
            {
                merged.Add(item);
            }
        }

        foreach (var item in deterministic)
        {
            var area = item.AffectedArea ?? "";
            if (seen.Add((area, item.Question)))
            {
                merged.Add(item);
            }
        }

        return merged.Count == 0 ? null : merged.ToArray();
    }

    internal static void ValidateHumanRevision(TaskDefinition previous, TaskDefinition definition,
        bool preserveRevision = false)
    {
        var criterionIds = definition.AcceptanceCriteria.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var candidate = previous with
        {
            Revision = preserveRevision ? previous.Revision : previous.Revision + 1,
            Kind = previous.IsManual ? definition.Kind : previous.Kind,
            Title = definition.Title,
            Objective = definition.Objective,
            Context = definition.Context,
            Scope = definition.Scope,
            Constraints = definition.Constraints,
            AcceptanceCriteria = definition.AcceptanceCriteria,
            TargetBranch = previous.IsManual ? definition.TargetBranch : previous.TargetBranch,
            Sources = definition.Sources,
            Prerequisites = definition.Prerequisites,
            Deliverable = definition.Deliverable,
            DeliveryMode = definition.DeliveryMode,
            RequireDeliveryApproval = definition.RequireDeliveryApproval,
            ConfirmationItems = definition.ConfirmationItems,
            WorktreeBranch = definition.WorktreeBranch,
        };
        if ((definition.DeliveryMode is null || Enum.IsDefined(definition.DeliveryMode.Value))
            && VerifiedTaskAdmission.DefinitionDigest(candidate) == VerifiedTaskAdmission.DefinitionDigest(definition))
        {
            return;
        }

        throw new InvalidDataException("An owner edit must retain its planning target, dependencies and source linkage.");
    }

    private static TaskSource[] ResolveSources(TaskSource[] existing, TaskDefinitionEdit edit)
    {
        if (!edit.UpdateLinkedIssues)
        {
            return existing;
        }

        var existingByIssue = existing.ToDictionary(item => item.Source.IssueId);
        var result = new List<TaskSource>();
        var seen = new HashSet<long>();
        foreach (var selection in edit.LinkedIssues ?? [])
        {
            if (selection is null || !seen.Add(selection.IssueId))
            {
                continue;
            }

            result.Add(existingByIssue.TryGetValue(selection.IssueId, out var prior)
                ? prior
                : new TaskSource(selection, []));
        }

        return result.ToArray();
    }

    private static TaskPrerequisite[] ResolvePrerequisites(
        IReadOnlyList<TaskPrerequisite> existing,
        TaskDefinitionEdit edit)
    {
        if (!edit.UpdatePrerequisites)
        {
            return existing.ToArray();
        }

        var result = new List<TaskPrerequisite>();
        var seen = new HashSet<(int?, string?)>();
        foreach (var item in edit.Prerequisites ?? [])
        {
            if (item is null || string.IsNullOrWhiteSpace(item.RequiredOutcome)
                || !seen.Add((item.TaskId, item.ExternalIssue)))
            {
                continue;
            }

            result.Add(item);
        }

        return result.ToArray();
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