// -----------------------------------------------------------------------
// <copyright file="DeliveryMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Tasks;

[StateMachine<DeliveryPhase>(GenerateTransitionMetadata = true)]
internal sealed partial class DeliveryMachine
{
    [TransitionTo(DeliveryPhase.AwaitingApproval, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.QueuedForIntegration,
        DeliveryPhase.Integrating, DeliveryPhase.ConflictRework, DeliveryPhase.FunctionalConflictEscalated,
        DeliveryPhase.MergeBlocked, DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask AwaitingApprovalAsync();

    [TransitionTo(DeliveryPhase.Approved, DeliveryPhase.AwaitingApproval)]
    public partial ValueTask ApprovedAsync();

    [TransitionTo(DeliveryPhase.InProgress, DeliveryPhase.LocalBranch, DeliveryPhase.DraftCreated,
        DeliveryPhase.AwaitingApproval, DeliveryPhase.Approved, DeliveryPhase.ConflictRework,
        DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.MergeBlocked, DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask InProgressAsync();

    [TransitionTo(DeliveryPhase.LocalBranch, DeliveryPhase.InProgress, DeliveryPhase.DraftCreated)]
    public partial ValueTask LocalBranchAsync();

    [TransitionTo(DeliveryPhase.DraftCreated, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch)]
    public partial ValueTask DraftCreatedAsync();

    [TransitionTo(DeliveryPhase.QueuedForIntegration, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.ConflictRework,
        DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.MergeBlocked, DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask QueuedForIntegrationAsync();

    [TransitionTo(DeliveryPhase.Integrating, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.QueuedForIntegration,
        DeliveryPhase.ConflictRework, DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.MergeBlocked,
        DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask IntegratingAsync();

    [TransitionTo(DeliveryPhase.WaitingForChecks, DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview)]
    public partial ValueTask WaitingForChecksAsync();

    [TransitionTo(DeliveryPhase.ReadyForReview, DeliveryPhase.Integrating, DeliveryPhase.WaitingForChecks)]
    public partial ValueTask ReadyForReviewAsync();

    [TransitionTo(DeliveryPhase.Merged, DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview,
        DeliveryPhase.WaitingForChecks)]
    public partial ValueTask MergedAsync();

    [TransitionTo(DeliveryPhase.DeliveredDirect, DeliveryPhase.Integrating)]
    public partial ValueTask DeliveredDirectAsync();

    [TransitionTo(DeliveryPhase.DeliveredLocal, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.Integrating)]
    public partial ValueTask DeliveredLocalAsync();

    [TransitionTo(DeliveryPhase.CompletedInvestigation, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.Integrating)]
    public partial ValueTask CompletedInvestigationAsync();

    [TransitionTo(DeliveryPhase.ConflictRework, DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview,
        DeliveryPhase.WaitingForChecks, DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.MergeBlocked,
        DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask ConflictReworkAsync();

    [TransitionTo(DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview,
        DeliveryPhase.WaitingForChecks, DeliveryPhase.ConflictRework, DeliveryPhase.MergeBlocked,
        DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask FunctionalConflictEscalatedAsync();

    [TransitionTo(DeliveryPhase.ClosedUnmerged, DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview,
        DeliveryPhase.WaitingForChecks)]
    public partial ValueTask ClosedUnmergedAsync();

    [TransitionTo(DeliveryPhase.MergeBlocked, DeliveryPhase.InProgress, DeliveryPhase.LocalBranch,
        DeliveryPhase.DraftCreated, DeliveryPhase.Approved, DeliveryPhase.QueuedForIntegration,
        DeliveryPhase.Integrating, DeliveryPhase.ReadyForReview, DeliveryPhase.WaitingForChecks,
        DeliveryPhase.ConflictRework, DeliveryPhase.FunctionalConflictEscalated, DeliveryPhase.ClosedUnmerged)]
    public partial ValueTask MergeBlockedAsync();
}