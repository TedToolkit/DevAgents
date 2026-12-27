// -----------------------------------------------------------------------
// <copyright file="PreparedTask.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparedTask(int Id, IReadOnlyList<TaskDefinition> Revisions, long? QueueOrder = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? LegacyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskControlEvent>? ControlHistory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskWorkflowRevision>? WorkflowRevisions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorktreeBranch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskDeliveryRecord? Delivery = null)
{
    [JsonIgnore]
    public TaskControlAction? LastControlAction
    {
        get
        {
            return ControlHistory is { Count: > 0, } history ? history[^1].Action : null;
        }
    }

    [JsonIgnore]
    public TaskDefinition Current
    {
        get
        {
            return Revisions[^1];
        }
    }

    [JsonIgnore]
    public bool IsDone
    {
        get
        {
            if (LastControlAction == TaskControlAction.Cancel)
            {
                return false;
            }

            if (Delivery?.DeliveryPhase is "Merged" or "DeliveredDirect" or "DeliveredLocal" or "CompletedInvestigation")
            {
                return true;
            }

            return WorkflowRevisions?.Any(rev =>
                rev.DefinitionRevision == Current.Revision
                && rev.Stages.Any(stage =>
                    stage.Kind == TaskWorkflowStageKind.Delivery
                    && stage.Attempts.Any(attempt => attempt.State == TaskWorkflowAttemptState.Passed))) == true;
        }
    }

    [JsonIgnore]
    public bool IsDelivering
    {
        get
        {
            return !IsArchived && Delivery?.DeliveryPhase is
                "QueuedForIntegration" or "Integrating" or "WaitingForChecks" or "ReadyForReview";
        }
    }

    [JsonIgnore]
    public bool NeedsDeliveryInput
    {
        get
        {
            return !IsArchived && Delivery?.DeliveryPhase is
                "FunctionalConflictEscalated" or "ClosedUnmerged" or "MergeBlocked";
        }
    }

    [JsonIgnore]
    public bool IsArchived
    {
        get
        {
            return LastControlAction == TaskControlAction.Cancel || IsDone;
        }
    }

    [JsonIgnore]
    public int? PreviewNumber { get; init; }

    [JsonIgnore]
    public string DisplayReference
    {
        get
        {
            return new ProjectObjectReference(ProjectObjectKind.Task, PreviewNumber ?? Id).ToString();
        }
    }

    [JsonIgnore]
    public string Reference
    {
        get
        {
            return DisplayReference;
        }
    }
}