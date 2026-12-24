// -----------------------------------------------------------------------
// <copyright file="PreparedTask.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparedTask(int Id, IReadOnlyList<TaskDefinition> Revisions, long? QueueOrder,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? LegacyId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskControlEvent>? ControlHistory = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<TaskWorkflowRevision>? WorkflowRevisions = null)
{
    [JsonIgnore]
    public TaskControlAction? LastControlAction
    {
        get
        {
            return ControlHistory is { Count: > 0, } history ? history[^1].Action : null;
        }
    }

    [JsonIgnore]
    public TaskDefinition Current
    {
        get
        {
            return Revisions[^1];
        }
    }

    [JsonIgnore]
    public int? PreviewNumber { get; init; }

    [JsonIgnore]
    public string DisplayReference
    {
        get
        {
            return new ProjectObjectReference(ProjectObjectKind.Task, PreviewNumber ?? Id).ToString();
        }
    }

    [JsonIgnore]
    public string Reference
    {
        get
        {
            return new ProjectObjectReference(ProjectObjectKind.Task, Id).ToString();
        }
    }
}