// -----------------------------------------------------------------------
// <copyright file="DeliveryMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Tasks.DeliveryPhase;

namespace DevAgents.Application.Tasks;

[TransitionGraph<DeliveryPhase>]
[TransitionTo(AwaitingApproval, InProgress, LocalBranch, DraftCreated, Approved, QueuedForIntegration, Integrating,
    ConflictRework, FunctionalConflictEscalated, MergeBlocked, ClosedUnmerged)]
[TransitionTo(Approved, AwaitingApproval)]
[TransitionTo(InProgress, LocalBranch, DraftCreated, AwaitingApproval, Approved, ConflictRework,
    FunctionalConflictEscalated, MergeBlocked, ClosedUnmerged)]
[TransitionTo(LocalBranch, InProgress, DraftCreated)]
[TransitionTo(DraftCreated, InProgress, LocalBranch)]
[TransitionTo(QueuedForIntegration, InProgress, LocalBranch, DraftCreated, Approved, ConflictRework,
    FunctionalConflictEscalated, MergeBlocked, ClosedUnmerged)]
[TransitionTo(Integrating, InProgress, LocalBranch, DraftCreated, Approved, QueuedForIntegration, ConflictRework,
    FunctionalConflictEscalated, MergeBlocked, ClosedUnmerged)]
[TransitionTo(WaitingForChecks, Integrating, ReadyForReview)]
[TransitionTo(ReadyForReview, Integrating, WaitingForChecks)]
[TransitionTo(Merged, Integrating, ReadyForReview, WaitingForChecks)]
[TransitionTo(DeliveredDirect, Integrating)]
[TransitionTo(DeliveredLocal, InProgress, LocalBranch, DraftCreated, Approved, Integrating)]
[TransitionTo(CompletedInvestigation, InProgress, LocalBranch, DraftCreated, Approved, Integrating)]
[TransitionTo(ConflictRework, Integrating, ReadyForReview, WaitingForChecks, FunctionalConflictEscalated, MergeBlocked,
    ClosedUnmerged)]
[TransitionTo(FunctionalConflictEscalated, Integrating, ReadyForReview, WaitingForChecks, ConflictRework, MergeBlocked,
    ClosedUnmerged)]
[TransitionTo(ClosedUnmerged, Integrating, ReadyForReview, WaitingForChecks)]
[TransitionTo(MergeBlocked, InProgress, LocalBranch, DraftCreated, Approved, QueuedForIntegration, Integrating,
    ReadyForReview, WaitingForChecks, ConflictRework, FunctionalConflictEscalated, ClosedUnmerged)]
internal static partial class DeliveryMachine;