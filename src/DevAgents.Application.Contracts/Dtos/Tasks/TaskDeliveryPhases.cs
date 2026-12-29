// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryPhases.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public static class TaskDeliveryPhases
{
    public const string AWAITING_APPROVAL = "AwaitingApproval";

    public const string APPROVED = "Approved";

    public const string IN_PROGRESS = "InProgress";

    public const string LOCAL_BRANCH = "LocalBranch";

    public const string DRAFT_CREATED = "DraftCreated";

    public const string QUEUED_FOR_INTEGRATION = "QueuedForIntegration";

    public const string INTEGRATING = "Integrating";

    public const string WAITING_FOR_CHECKS = "WaitingForChecks";

    public const string READY_FOR_REVIEW = "ReadyForReview";

    public const string MERGED = "Merged";

    public const string DELIVERED_DIRECT = "DeliveredDirect";

    public const string DELIVERED_LOCAL = "DeliveredLocal";

    public const string COMPLETED_INVESTIGATION = "CompletedInvestigation";

    public const string CONFLICT_REWORK = "ConflictRework";

    public const string FUNCTIONAL_CONFLICT_ESCALATED = "FunctionalConflictEscalated";

    public const string CLOSED_UNMERGED = "ClosedUnmerged";

    public const string MERGE_BLOCKED = "MergeBlocked";
}