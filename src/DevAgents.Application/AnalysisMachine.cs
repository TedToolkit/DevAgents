// -----------------------------------------------------------------------
// <copyright file="AnalysisMachine.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using TedToolkit.Orchestration.StateMachine;

namespace DevAgents.Application;

[StateMachine<ManagedIssueAnalysisState, ManagedIssueAnalysisState>]
internal sealed partial class AnalysisMachine
{
    public required ManagedIssue Previous { get; init; }

    public required ManagedIssue Updated { get; init; }

    [TransitionTo(ManagedIssueAnalysisState.Missing, ManagedIssueAnalysisState.Stale,
        ManagedIssueAnalysisState.Failed, Guard = nameof(HasNoDefinition))]
    public partial void Missing();

    [TransitionTo(ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Failed,
        Guard = nameof(CanRestore))]
    public partial void Ready();

    [TransitionTo(ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Failed,
        Guard = nameof(CanRestore))]
    public partial void NeedsInput();

    [TransitionTo(ManagedIssueAnalysisState.Stale, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Failed)]
    public partial void Stale();

    [TransitionTo(ManagedIssueAnalysisState.Failed, ManagedIssueAnalysisState.Missing,
        ManagedIssueAnalysisState.Ready, ManagedIssueAnalysisState.NeedsInput, ManagedIssueAnalysisState.Stale)]
    public partial void Failed();

    private bool HasNoDefinition()
    {
        return Previous.Current is null;
    }

    private bool CanRestore()
    {
        // A refresh can restore the prior definition after stale evidence or a failed read.
        return Previous.Current != Updated.Current
            || State is ManagedIssueAnalysisState.Stale or ManagedIssueAnalysisState.Failed;
    }
}