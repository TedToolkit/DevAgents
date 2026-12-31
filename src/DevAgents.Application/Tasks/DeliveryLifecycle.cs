// -----------------------------------------------------------------------
// <copyright file="DeliveryLifecycle.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Stateless;

using static DevAgents.Application.Contracts.Dtos.TaskDeliveryPhases;

namespace DevAgents.Application.Tasks;

internal static class DeliveryLifecycle
{
    internal static void Check(string? current, string? next)
    {
        // Unphased legacy records acquire their first phase when next observed.
        if (current == next || string.IsNullOrEmpty(current))
        {
            return;
        }

        var machine = new StateMachine<string, string>(current);
        foreach (var phase in new[] { IN_PROGRESS, LOCAL_BRANCH, DRAFT_CREATED, })
        {
            Lifecycle.Permit(machine, phase, IN_PROGRESS, LOCAL_BRANCH, DRAFT_CREATED, AWAITING_APPROVAL,
                QUEUED_FOR_INTEGRATION, INTEGRATING, DELIVERED_LOCAL, COMPLETED_INVESTIGATION, MERGE_BLOCKED);
        }

        Lifecycle.Permit(machine, AWAITING_APPROVAL, APPROVED, IN_PROGRESS);
        Lifecycle.Permit(machine, APPROVED, AWAITING_APPROVAL, IN_PROGRESS, QUEUED_FOR_INTEGRATION, INTEGRATING,
            DELIVERED_LOCAL, COMPLETED_INVESTIGATION, MERGE_BLOCKED);
        Lifecycle.Permit(machine, QUEUED_FOR_INTEGRATION, INTEGRATING, MERGE_BLOCKED, AWAITING_APPROVAL);
        Lifecycle.Permit(machine, INTEGRATING, AWAITING_APPROVAL, DELIVERED_DIRECT, DELIVERED_LOCAL, COMPLETED_INVESTIGATION);
        foreach (var phase in new[] { INTEGRATING, READY_FOR_REVIEW, WAITING_FOR_CHECKS, })
        {
            Lifecycle.Permit(machine, phase, WAITING_FOR_CHECKS, READY_FOR_REVIEW, MERGED, CLOSED_UNMERGED,
                MERGE_BLOCKED, CONFLICT_REWORK, FUNCTIONAL_CONFLICT_ESCALATED);
        }

        foreach (var phase in new[] { CONFLICT_REWORK, FUNCTIONAL_CONFLICT_ESCALATED, MERGE_BLOCKED, CLOSED_UNMERGED, })
        {
            Lifecycle.Permit(machine, phase, IN_PROGRESS, CONFLICT_REWORK, FUNCTIONAL_CONFLICT_ESCALATED,
                MERGE_BLOCKED, AWAITING_APPROVAL, QUEUED_FOR_INTEGRATION, INTEGRATING);
        }

        machine.Fire(next ?? throw new InvalidOperationException("Cannot discard an active delivery phase."));
    }
}