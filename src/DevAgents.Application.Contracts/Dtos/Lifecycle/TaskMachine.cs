// -----------------------------------------------------------------------
// <copyright file="TaskMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.TaskDisplayStatus;

namespace DevAgents.Application.Contracts.Dtos;

[TransitionGraph<TaskDisplayStatus, LifecycleTrigger>(GenerateTransitionMetadata = true)]
[TransitionOn(LifecycleTrigger.Validate, Backlog, NeedsConfirmation)]
[TransitionOn(LifecycleTrigger.ValidateAndStart, Queued, NeedsConfirmation)]
[TransitionOn(LifecycleTrigger.Start, Queued, Backlog)]
[TransitionOn(LifecycleTrigger.Block, Blocked, Backlog, Queued, Paused)]
[TransitionOn(LifecycleTrigger.Resume, Queued, Paused)]
[TransitionOn(LifecycleTrigger.Unblock, Queued, Blocked)]
[TransitionOn(LifecycleTrigger.Dispatch, Running, Queued)]
[TransitionOn(LifecycleTrigger.RequestInput, NeedsInput, Running, Delivering, Queued)]
[TransitionOn(LifecycleTrigger.SupplyInput, Queued, NeedsInput)]
[TransitionOn(LifecycleTrigger.Deliver, Delivering, Running)]
[TransitionOn(LifecycleTrigger.Complete, Done, Delivering)]
[TransitionOn(LifecycleTrigger.Rework, Running, Delivering)]
[TransitionOn(LifecycleTrigger.Fail, Failed, Running, Queued)]
[TransitionOn(LifecycleTrigger.Retry, Queued, Failed)]
[TransitionOn(LifecycleTrigger.Pause, Paused, Queued, Running, Delivering, NeedsInput, Failed)]
[TransitionOn(LifecycleTrigger.Cancel, Cancelled, Backlog, Paused, Queued, Blocked, Running, Delivering, NeedsInput,
    NeedsConfirmation, Failed)]
[TransitionOn(LifecycleTrigger.Clarify, NeedsConfirmation, Running)]
internal static partial class TaskMachine;