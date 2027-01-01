// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowValidation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static class TaskWorkflowValidation
{
    internal static bool HasFailedAttempt(PreparedTask task, int? definitionRevision = null, DateTimeOffset? before = null)
    {
        var revision = definitionRevision ?? task.Current.Revision;

        // Each historical retry must be justified by evidence available at that Start, even after later revisions.
        var attempt = task.WorkflowRevisions?.Where(item => item.DefinitionRevision == revision)
            .SelectMany(workflow => workflow.Stages.Concat(workflow.Slices.SelectMany(slice => slice.Stages)))
            .SelectMany(stage => stage.Attempts)
            .Where(item => before is not { } cutoff || (item.FinishedAt ?? item.StartedAt) <= cutoff)
            .OrderBy(item => item.StartedAt)
            .ThenBy(item => item.Number)
            .LastOrDefault();
        if (attempt is null || attempt.State is not (TaskWorkflowAttemptState.Failed or TaskWorkflowAttemptState.Interrupted))
        {
            return false;
        }

        var started = task.ControlHistory
            ?.LastOrDefault(item => item.Action == TaskControlAction.Start && item.DefinitionRevision == revision
                && (before is not { } cutoff || item.At < cutoff));
        return started is null || (attempt.FinishedAt ?? attempt.StartedAt) >= started.At;
    }

    internal static void Validate(PreparedTask task)
    {
        var revisions = task.WorkflowRevisions ?? [];
        if (revisions.Any(item => item is null)
            || !revisions.Select(item => item.Revision).SequenceEqual(Enumerable.Range(1, revisions.Count)))
        {
            throw new InvalidDataException("The Task workflow revision history is invalid.");
        }

        foreach (var workflow in revisions)
        {
            var definition = task.Revisions.SingleOrDefault(item => item.Revision == workflow.DefinitionRevision);
            if (definition is null || workflow.Stages is null || workflow.Slices is null)
            {
                throw new InvalidDataException("The Task workflow requires a known Task Definition revision.");
            }

            var criteria = definition.AcceptanceCriteria.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            ValidateSlices(workflow.Slices, criteria);
            var stages = workflow.Stages.Concat(workflow.Slices.SelectMany(slice => slice.Stages)).ToArray();
            if (stages.Any(stage => stage is null) || stages.Select(stage => stage.Id).Distinct().Count() != stages.Length)
            {
                throw new InvalidDataException("Task workflow stage identities must be unique within a revision.");
            }

            foreach (var stage in stages)
            {
                ValidateStage(stage);
            }
        }
    }

    private static void ValidateSlices(IReadOnlyList<TaskImplementationSlice> slices, HashSet<string> criteria)
    {
        if (!slices.Any(slice => slice is null || slice.Id <= 0 || string.IsNullOrWhiteSpace(slice.Title)
                || string.IsNullOrWhiteSpace(slice.Objective) || slice.CriterionIds is not { Count: > 0, }
                || slice.CriterionIds.Any(id => !criteria.Contains(id)) || slice.Stages is null
                || slice.TargetFiles?.Any(string.IsNullOrWhiteSpace) == true)
            && slices.Select(slice => slice.Id).Distinct().Count() == slices.Count)
        {
            return;
        }

        throw new InvalidDataException("The Task workflow contains an invalid implementation slice or criterion link.");
    }

    private static void ValidateStage(TaskWorkflowStage stage)
    {
        if (stage.Id > 0 && !string.IsNullOrWhiteSpace(stage.Title) && Enum.IsDefined(stage.Kind)
            && stage.Attempts?.All(ValidAttempt) == true
            && stage.Attempts.Select(attempt => attempt.Number).SequenceEqual(Enumerable.Range(1, stage.Attempts.Count))
            && stage.Attempts.Take(stage.Attempts.Count - 1).All(attempt => attempt.State != TaskWorkflowAttemptState.Running))
        {
            return;
        }

        throw new InvalidDataException("The Task workflow stage or attempt history is invalid.");
    }

    private static bool ValidAttempt(TaskWorkflowAttempt attempt)
    {
        return attempt is not null && Enum.IsDefined(attempt.State) && Enum.IsDefined(attempt.Actor) && attempt.StartedAt != default
            && (attempt.State == TaskWorkflowAttemptState.Running ? attempt.FinishedAt is null : attempt.FinishedAt >= attempt.StartedAt)
            && (attempt.Runtime is null || Enum.IsDefined(attempt.Runtime.Value))
            && attempt.Evidence?.All(evidence => evidence is not null && Enum.IsDefined(evidence.Kind)
                && !string.IsNullOrWhiteSpace(evidence.Summary)
                && (evidence.Kind != TaskWorkflowEvidenceKind.Verified || !string.IsNullOrWhiteSpace(evidence.ArtifactReference))) == true;
    }
}