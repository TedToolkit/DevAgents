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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskDeliveryRecord? Delivery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DeliveryApprovalRequired = null)
{
    /// <summary>Older Prepare builds assigned an order without issuing a workflow start.</summary>
    [JsonIgnore]
    public bool HasUnstartedQueueEntry
    {
        get
        {
            return QueueOrder is not null && LastControlAction is null && WorkflowRevisions is not { Count: > 0, }
                && !Current.IsManual && Current.Sources.Count > 0;
        }
    }

    [JsonIgnore]
    public bool? FrozenDeliveryApproval
    {
        get
        {
            return DeliveryApprovalRequired ?? (ControlHistory?.Any(item => item.Action == TaskControlAction.Start) == true
                ? false
                : null);
        }
    }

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

    /// <summary>Cancellation keeps the historical definition but releases its Issue requirements. Done work still counts.</summary>
    [JsonIgnore]
    public bool RetainsIssueCoverage
    {
        get
        {
            return LastControlAction != TaskControlAction.Cancel;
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

            if (Delivery?.DeliveryPhase is TaskDeliveryPhases.MERGED or TaskDeliveryPhases.DELIVERED_DIRECT
                or TaskDeliveryPhases.DELIVERED_LOCAL or TaskDeliveryPhases.COMPLETED_INVESTIGATION)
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
                TaskDeliveryPhases.QUEUED_FOR_INTEGRATION or TaskDeliveryPhases.INTEGRATING
                or TaskDeliveryPhases.WAITING_FOR_CHECKS or TaskDeliveryPhases.READY_FOR_REVIEW;
        }
    }

    [JsonIgnore]
    public bool HasSupersededApproval
    {
        get
        {
            return Delivery is { DeliveryPhase: TaskDeliveryPhases.AWAITING_APPROVAL, ApprovalDefinitionRevision: { } revision, }
                && revision != Current.Revision;
        }
    }

    [JsonIgnore]
    public bool NeedsDeliveryInput
    {
        get
        {
            return !IsArchived && !HasSupersededApproval && Delivery?.DeliveryPhase is
                TaskDeliveryPhases.FUNCTIONAL_CONFLICT_ESCALATED
                or TaskDeliveryPhases.CLOSED_UNMERGED
                or TaskDeliveryPhases.MERGE_BLOCKED
                or TaskDeliveryPhases.AWAITING_APPROVAL;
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