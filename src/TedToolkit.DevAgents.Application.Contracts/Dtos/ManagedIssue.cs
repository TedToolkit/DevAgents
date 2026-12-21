// -----------------------------------------------------------------------
// <copyright file="ManagedIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ManagedIssue(int Id, IReadOnlyList<ObservedIssue> Observations, IReadOnlyList<IssueDefinition> Definitions,
    string? Diagnostic = null)
{
    [JsonIgnore]
    public ObservedIssue Source
    {
        get
        {
            return Observations[^1];
        }
    }

    [JsonIgnore]
    public IssueDefinition? Current
    {
        get
        {
            return Definitions.LastOrDefault();
        }
    }

    [JsonIgnore]
    public bool IsStale
    {
        get
        {
            return Current is not null && Current.Source != Source.Reference;
        }
    }

    [JsonIgnore]
    public ManagedIssueAnalysisState AnalysisState
    {
        get
        {
            return IsStale ? ManagedIssueAnalysisState.Stale
                : Diagnostic is not null ? ManagedIssueAnalysisState.Failed
                : Current is null ? ManagedIssueAnalysisState.Missing
                : Current.OpenQuestions.Count > 0 ? ManagedIssueAnalysisState.NeedsInput
                : ManagedIssueAnalysisState.Ready;
        }
    }

    [JsonIgnore]
    public string Reference
    {
        get
        {
            return new ProjectObjectReference(ProjectObjectKind.Issue, Id).ToString();
        }
    }
}