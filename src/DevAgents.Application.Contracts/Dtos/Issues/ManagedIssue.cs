// -----------------------------------------------------------------------
// <copyright file="ManagedIssue.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ManagedIssue(int Id, IReadOnlyList<ObservedIssue> Observations, IReadOnlyList<IssueDefinition> Definitions,
    string? Diagnostic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeIssueDiscussion? Discussion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskIssueSelection? CurrentSource = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? CurrentDefinitionVersion = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IssueAnnotation>? AnnotationHistory = null)
{
    [JsonIgnore]
    public IssueAnnotation? CurrentAnnotation
    {
        get
        {
            return AnnotationHistory is { Count: > 0, } history ? history[^1] : null;
        }
    }

    [JsonIgnore]
    public bool ObservationStale { get; init; }

    [JsonIgnore]
    public ObservedIssue Source
    {
        get
        {
            return CurrentSource is { } current ? Observations.Single(item => item.Reference == current) : Observations[^1];
        }
    }

    [JsonIgnore]
    public IssueDefinition? Current
    {
        get
        {
            if (CurrentDefinitionVersion is { } version)
            {
                return Definitions.Single(item => item.Version == version);
            }

            return Definitions.Count > 0 ? Definitions[^1] : null;
        }
    }

    [JsonIgnore]
    public bool IsStale
    {
        get
        {
            return ObservationStale || (Current is not null && (Current.Source != Source.Reference
                || Current.Provenance.Annotation != CurrentAnnotation
                || (Discussion is not null && (Discussion.Source != Source.Reference || !Discussion.IsAvailable
                    || Discussion.Digest != Current.Provenance.Discussion?.Digest))));
        }
    }

    [JsonIgnore]
    public ManagedIssueAnalysisState AnalysisState
    {
        get
        {
            if (IsStale)
            {
                return ManagedIssueAnalysisState.Stale;
            }

            if (Diagnostic is not null)
            {
                return ManagedIssueAnalysisState.Failed;
            }

            if (Current is not { } current)
            {
                return ManagedIssueAnalysisState.Missing;
            }

            return current.OpenQuestions.Count > 0 ? ManagedIssueAnalysisState.NeedsInput : ManagedIssueAnalysisState.Ready;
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