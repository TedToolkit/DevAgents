// -----------------------------------------------------------------------
// <copyright file="AttemptMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.TaskWorkflowAttemptState;

namespace DevAgents.Application;

[TransitionGraph<TaskWorkflowAttemptState>]
[TransitionFrom(Running, Passed, Failed, Interrupted, NeedsInput, ChangesRequested)]
internal static partial class AttemptMachine;