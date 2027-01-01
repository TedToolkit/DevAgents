// -----------------------------------------------------------------------
// <copyright file="PreparationMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

using static DevAgents.Application.Contracts.Dtos.PreparationStatus;

namespace DevAgents.Application;

[TransitionGraph<PreparationStatus>]
[TransitionTo(Preparing, NeedsInput, Failed, Interrupted)]
[TransitionTo(Prepared, Preparing, NeedsInput)]
[TransitionTo(NeedsInput, Preparing)]
[TransitionTo(NoAction, Preparing)]
[TransitionTo(Failed, Preparing)]
[TransitionTo(Interrupted, Preparing)]
internal static partial class PreparationMachine;