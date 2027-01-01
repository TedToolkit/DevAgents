// -----------------------------------------------------------------------
// <copyright file="ReviewMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.ReviewExecutionStatus;

namespace DevAgents.Application.Contracts.Dtos;

[TransitionGraph<ReviewExecutionStatus, LifecycleTrigger>(GenerateTransitionMetadata = true)]
[TransitionOn(LifecycleTrigger.Start, Queued, Idle)]
[TransitionOn(LifecycleTrigger.Dispatch, Running, Queued)]
[TransitionOn(LifecycleTrigger.FinishReview, ReadyForTriage, Running)]
[TransitionOn(LifecycleTrigger.Publish, Publishing, ReadyForTriage)]
[TransitionOn(LifecycleTrigger.ConfirmPublication, Published, Publishing)]
[TransitionOn(LifecycleTrigger.Fail, Failed, Running, Publishing, Queued)]
[TransitionOn(LifecycleTrigger.Retry, Queued, Failed)]
[TransitionOn(LifecycleTrigger.Pause, Paused, Queued, Running)]
[TransitionOn(LifecycleTrigger.Resume, Queued, Paused)]
[TransitionOn(LifecycleTrigger.Cancel, Cancelled, Paused, Queued, Running, ReadyForTriage, Failed)]
[TransitionOn(LifecycleTrigger.ReReview, Queued, ReadyForTriage, Published, Cancelled)]
[TransitionOn(LifecycleTrigger.Defer, Queued, Running)]
internal static partial class ReviewMachine;