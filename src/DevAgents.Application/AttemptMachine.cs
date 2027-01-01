// -----------------------------------------------------------------------
// <copyright file="AttemptMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application;

[StateMachine<TaskWorkflowAttemptState>(GenerateTransitionMetadata = true)]
internal sealed partial class AttemptMachine
{
    [TransitionTo(TaskWorkflowAttemptState.Passed, TaskWorkflowAttemptState.Running)]
    public partial ValueTask PassedAsync();

    [TransitionTo(TaskWorkflowAttemptState.Failed, TaskWorkflowAttemptState.Running)]
    public partial ValueTask FailedAsync();

    [TransitionTo(TaskWorkflowAttemptState.Interrupted, TaskWorkflowAttemptState.Running)]
    public partial ValueTask InterruptedAsync();

    [TransitionTo(TaskWorkflowAttemptState.NeedsInput, TaskWorkflowAttemptState.Running)]
    public partial ValueTask NeedsInputAsync();

    [TransitionTo(TaskWorkflowAttemptState.ChangesRequested, TaskWorkflowAttemptState.Running)]
    public partial ValueTask ChangesRequestedAsync();
}