// -----------------------------------------------------------------------
// <copyright file="PreparationMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application;

[StateMachine<PreparationStatus>(GenerateTransitionMetadata = true)]
internal sealed partial class PreparationMachine
{
    [TransitionTo(PreparationStatus.Preparing, PreparationStatus.NeedsInput, PreparationStatus.Failed,
        PreparationStatus.Interrupted)]
    public partial ValueTask PreparingAsync();

    [TransitionTo(PreparationStatus.Prepared, PreparationStatus.Preparing, PreparationStatus.NeedsInput)]
    public partial ValueTask PreparedAsync();

    [TransitionTo(PreparationStatus.NeedsInput, PreparationStatus.Preparing)]
    public partial ValueTask NeedsInputAsync();

    [TransitionTo(PreparationStatus.NoAction, PreparationStatus.Preparing)]
    public partial ValueTask NoActionAsync();

    [TransitionTo(PreparationStatus.Failed, PreparationStatus.Preparing)]
    public partial ValueTask FailedAsync();

    [TransitionTo(PreparationStatus.Interrupted, PreparationStatus.Preparing)]
    public partial ValueTask InterruptedAsync();
}