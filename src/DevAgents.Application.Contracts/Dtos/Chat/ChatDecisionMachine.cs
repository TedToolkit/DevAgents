// -----------------------------------------------------------------------
// <copyright file="ChatDecisionMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.ChatDecisionState;

namespace DevAgents.Application.Contracts.Dtos;

[TransitionGraph<ChatDecisionState>]
[TransitionTo(Approved, Pending)]
[TransitionTo(Rejected, Pending)]
[TransitionTo(Superseded, Pending)]
[TransitionTo(Stale, Approved, Failed)]
[TransitionTo(Reconcile, Approved, Failed, Reconcile)]
[TransitionTo(Failed, Approved, Failed, Reconcile)]
[TransitionTo(Completed, Approved, Failed, Reconcile)]
internal static partial class ChatDecisionMachine;