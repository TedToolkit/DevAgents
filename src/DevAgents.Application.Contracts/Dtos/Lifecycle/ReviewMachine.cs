// -----------------------------------------------------------------------
// <copyright file="ReviewMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

[StateMachine<ReviewExecutionStatus, LifecycleTrigger>(GenerateTransitionMetadata = true, GenerateTransitionValidation = true)]
internal sealed partial class ReviewMachine
{
    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Idle)]
    public partial void Start();

    [TransitionTo(ReviewExecutionStatus.Running, ReviewExecutionStatus.Queued)]
    public partial void Dispatch();

    [TransitionTo(ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Running)]
    public partial void FinishReview();

    [TransitionTo(ReviewExecutionStatus.Publishing, ReviewExecutionStatus.ReadyForTriage)]
    public partial void Publish();

    [TransitionTo(ReviewExecutionStatus.Published, ReviewExecutionStatus.Publishing)]
    public partial void ConfirmPublication();

    [TransitionTo(ReviewExecutionStatus.Failed, ReviewExecutionStatus.Running, ReviewExecutionStatus.Publishing,
        ReviewExecutionStatus.Queued)]
    public partial void Fail();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Failed)]
    public partial void Retry();

    [TransitionTo(ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running)]
    public partial void Pause();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Paused)]
    public partial void Resume();

    [TransitionTo(ReviewExecutionStatus.Cancelled, ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued,
        ReviewExecutionStatus.Running, ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Failed)]
    public partial void Cancel();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.ReadyForTriage,
        ReviewExecutionStatus.Published, ReviewExecutionStatus.Cancelled)]
    public partial void ReReview();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running)]
    public partial void Defer();
}