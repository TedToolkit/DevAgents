// -----------------------------------------------------------------------
// <copyright file="DeliveryPhase.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

internal enum DeliveryPhase
{
    AwaitingApproval = 0,

    Approved = 1,

    InProgress = 2,

    LocalBranch = 3,

    DraftCreated = 4,

    QueuedForIntegration = 5,

    Integrating = 6,

    WaitingForChecks = 7,

    ReadyForReview = 8,

    Merged = 9,

    DeliveredDirect = 10,

    DeliveredLocal = 11,

    CompletedInvestigation = 12,

    ConflictRework = 13,

    FunctionalConflictEscalated = 14,

    ClosedUnmerged = 15,

    MergeBlocked = 16,
}