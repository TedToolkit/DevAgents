// -----------------------------------------------------------------------
// <copyright file="AnalysisMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application;

[StateMachine<ManagedIssueAnalysisState>]
internal sealed partial class AnalysisMachine
{
    [TransitionTo(ManagedIssueAnalysisState.Missing, ManagedIssueAnalysisState.Stale,
        ManagedIssueAnalysisState.Failed)]
    public partial ValueTask MissingAsync(bool noDefinition);

    [TransitionTo(ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Failed,
        Guard = nameof(CanRestore))]
    public partial ValueTask ReadyAsync(bool changed);

    [TransitionTo(ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Failed,
        Guard = nameof(CanRestore))]
    public partial ValueTask NeedsInputAsync(bool changed);

    [TransitionTo(ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Failed)]
    public partial ValueTask StaleAsync();

    [TransitionTo(ManagedIssueAnalysisState.Failed, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Stale)]
    public partial ValueTask FailedAsync();

    private static bool CanMissing(bool noDefinition)
    {
        return noDefinition;
    }

    private bool CanRestore(bool changed)
    {
        // A refresh can restore the prior definition after stale evidence or a failed read.
        return changed || State is ManagedIssueAnalysisState.Stale or ManagedIssueAnalysisState.Failed;
    }
}