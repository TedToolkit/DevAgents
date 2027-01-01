// -----------------------------------------------------------------------
// <copyright file="ReviewMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application.Contracts.Dtos;

[StateMachine<ReviewExecutionStatus>(GenerateTransitionMetadata = true)]
internal sealed partial class ReviewMachine
{
    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Idle)]
    public partial ValueTask StartAsync();

    [TransitionTo(ReviewExecutionStatus.Running, ReviewExecutionStatus.Queued)]
    public partial ValueTask DispatchAsync();

    [TransitionTo(ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Running)]
    public partial ValueTask FinishReviewAsync();

    [TransitionTo(ReviewExecutionStatus.Publishing, ReviewExecutionStatus.ReadyForTriage)]
    public partial ValueTask PublishAsync();

    [TransitionTo(ReviewExecutionStatus.Published, ReviewExecutionStatus.Publishing)]
    public partial ValueTask ConfirmPublicationAsync();

    [TransitionTo(ReviewExecutionStatus.Failed, ReviewExecutionStatus.Running, ReviewExecutionStatus.Publishing,
        ReviewExecutionStatus.Queued)]
    public partial ValueTask FailAsync();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Failed)]
    public partial ValueTask RetryAsync();

    [TransitionTo(ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running)]
    public partial ValueTask PauseAsync();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Paused)]
    public partial ValueTask ResumeAsync();

    [TransitionTo(ReviewExecutionStatus.Cancelled, ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued,
        ReviewExecutionStatus.Running, ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Failed)]
    public partial ValueTask CancelAsync();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.ReadyForTriage,
        ReviewExecutionStatus.Published, ReviewExecutionStatus.Cancelled)]
    public partial ValueTask ReReviewAsync();

    [TransitionTo(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running)]
    public partial ValueTask DeferAsync();
}