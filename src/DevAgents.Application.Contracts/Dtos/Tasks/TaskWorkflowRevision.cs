// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowRevision.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record TaskWorkflowRevision(int Revision, int DefinitionRevision, IReadOnlyList<TaskWorkflowStage> Stages,
    IReadOnlyList<TaskImplementationSlice> Slices,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskWorkflowProfile? Profile = null)
{
    [JsonIgnore]
    public string? LatestOwnerFeedback
    {
        get
        {
            return Stages.FirstOrDefault(stage => stage.Kind == TaskWorkflowStageKind.Review)
                ?.Attempts.LastOrDefault(attempt => attempt.Actor == TaskWorkflowActor.Human
                    && attempt.State == TaskWorkflowAttemptState.ChangesRequested)?.Summary;
        }
    }
}