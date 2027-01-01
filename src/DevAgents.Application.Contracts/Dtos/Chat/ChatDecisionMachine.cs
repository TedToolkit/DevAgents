// -----------------------------------------------------------------------
// <copyright file="ChatDecisionMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

[StateMachine<ChatDecisionState>(GenerateTransitionMetadata = true)]
internal sealed partial class ChatDecisionMachine
{
    [TransitionTo(ChatDecisionState.Approved, ChatDecisionState.Pending)]
    public partial ValueTask ApproveAsync();

    [TransitionTo(ChatDecisionState.Rejected, ChatDecisionState.Pending)]
    public partial ValueTask RejectAsync();

    [TransitionTo(ChatDecisionState.Superseded, ChatDecisionState.Pending)]
    public partial ValueTask SupersedeAsync();

    [TransitionTo(ChatDecisionState.Stale, ChatDecisionState.Approved, ChatDecisionState.Failed)]
    public partial ValueTask InvalidateAsync();

    [TransitionTo(ChatDecisionState.Reconcile, ChatDecisionState.Approved, ChatDecisionState.Failed, ChatDecisionState.Reconcile)]
    public partial ValueTask ReconcileAsync();

    [TransitionTo(ChatDecisionState.Failed, ChatDecisionState.Approved, ChatDecisionState.Failed, ChatDecisionState.Reconcile)]
    public partial ValueTask FailAsync();

    [TransitionTo(ChatDecisionState.Completed, ChatDecisionState.Approved, ChatDecisionState.Failed, ChatDecisionState.Reconcile)]
    public partial ValueTask CompleteAsync();
}