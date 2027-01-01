// -----------------------------------------------------------------------
// <copyright file="TaskMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

[StateMachine<TaskDisplayStatus, LifecycleTrigger>(GenerateTransitionMetadata = true, GenerateTransitionValidation = true)]
internal sealed partial class TaskMachine
{
    [TransitionTo(TaskDisplayStatus.Backlog, TaskDisplayStatus.NeedsConfirmation)]
    public partial void Validate();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.NeedsConfirmation)]
    public partial void ValidateAndStart();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Backlog)]
    public partial void Start();

    [TransitionTo(TaskDisplayStatus.Blocked, TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued,
        TaskDisplayStatus.Paused)]
    public partial void Block();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Paused)]
    public partial void Resume();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Blocked)]
    public partial void Unblock();

    [TransitionTo(TaskDisplayStatus.Running, TaskDisplayStatus.Queued)]
    public partial void Dispatch();

    [TransitionTo(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Running, TaskDisplayStatus.Delivering,
        TaskDisplayStatus.Queued)]
    public partial void RequestInput();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.NeedsInput)]
    public partial void SupplyInput();

    [TransitionTo(TaskDisplayStatus.Delivering, TaskDisplayStatus.Running)]
    public partial void Deliver();

    [TransitionTo(TaskDisplayStatus.Done, TaskDisplayStatus.Delivering)]
    public partial void Complete();

    [TransitionTo(TaskDisplayStatus.Running, TaskDisplayStatus.Delivering)]
    public partial void Rework();

    [TransitionTo(TaskDisplayStatus.Failed, TaskDisplayStatus.Running, TaskDisplayStatus.Queued)]
    public partial void Fail();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Failed)]
    public partial void Retry();

    [TransitionTo(TaskDisplayStatus.Paused, TaskDisplayStatus.Queued, TaskDisplayStatus.Running,
        TaskDisplayStatus.Delivering, TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Failed)]
    public partial void Pause();

    [TransitionTo(TaskDisplayStatus.Cancelled, TaskDisplayStatus.Backlog, TaskDisplayStatus.Paused,
        TaskDisplayStatus.Queued, TaskDisplayStatus.Blocked, TaskDisplayStatus.Running, TaskDisplayStatus.Delivering,
        TaskDisplayStatus.NeedsInput, TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Failed)]
    public partial void Cancel();

    [TransitionTo(TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Running)]
    public partial void Clarify();
}