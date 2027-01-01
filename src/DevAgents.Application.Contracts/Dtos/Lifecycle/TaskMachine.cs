// -----------------------------------------------------------------------
// <copyright file="TaskMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

[StateMachine<TaskDisplayStatus>(GenerateTransitionMetadata = true)]
internal sealed partial class TaskMachine
{
    [TransitionTo(TaskDisplayStatus.Backlog, TaskDisplayStatus.NeedsConfirmation)]
    public partial ValueTask ValidateAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.NeedsConfirmation)]
    public partial ValueTask ValidateAndStartAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Backlog)]
    public partial ValueTask StartAsync();

    [TransitionTo(TaskDisplayStatus.Blocked, TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued,
        TaskDisplayStatus.Paused)]
    public partial ValueTask BlockAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Paused)]
    public partial ValueTask ResumeAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Blocked)]
    public partial ValueTask UnblockAsync();

    [TransitionTo(TaskDisplayStatus.Running, TaskDisplayStatus.Queued)]
    public partial ValueTask DispatchAsync();

    [TransitionTo(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Running, TaskDisplayStatus.Delivering,
        TaskDisplayStatus.Queued)]
    public partial ValueTask RequestInputAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.NeedsInput)]
    public partial ValueTask SupplyInputAsync();

    [TransitionTo(TaskDisplayStatus.Delivering, TaskDisplayStatus.Running)]
    public partial ValueTask DeliverAsync();

    [TransitionTo(TaskDisplayStatus.Done, TaskDisplayStatus.Delivering)]
    public partial ValueTask CompleteAsync();

    [TransitionTo(TaskDisplayStatus.Running, TaskDisplayStatus.Delivering)]
    public partial ValueTask ReworkAsync();

    [TransitionTo(TaskDisplayStatus.Failed, TaskDisplayStatus.Running, TaskDisplayStatus.Queued)]
    public partial ValueTask FailAsync();

    [TransitionTo(TaskDisplayStatus.Queued, TaskDisplayStatus.Failed)]
    public partial ValueTask RetryAsync();

    [TransitionTo(TaskDisplayStatus.Paused, TaskDisplayStatus.Queued, TaskDisplayStatus.Running,
        TaskDisplayStatus.Delivering, TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Failed)]
    public partial ValueTask PauseAsync();

    [TransitionTo(TaskDisplayStatus.Cancelled, TaskDisplayStatus.Backlog, TaskDisplayStatus.Paused,
        TaskDisplayStatus.Queued, TaskDisplayStatus.Blocked, TaskDisplayStatus.Running, TaskDisplayStatus.Delivering,
        TaskDisplayStatus.NeedsInput, TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Failed)]
    public partial ValueTask CancelAsync();

    [TransitionTo(TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Running)]
    public partial ValueTask ClarifyAsync();
}