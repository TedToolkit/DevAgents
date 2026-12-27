// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed class TaskWorkflowChangedEventArgs(
    Guid projectStateId,
    RepositoryIdentity project,
    int taskId,
    string? activeStageTitle = null,
    string? progressMessage = null,
    TaskWorkflowChangeKind kind = TaskWorkflowChangeKind.StateChanged) : EventArgs
{
    public Guid ProjectStateId { get; } = projectStateId;

    public RepositoryIdentity Project { get; } = project;

    public int TaskId { get; } = taskId;

    public string? ActiveStageTitle { get; } = activeStageTitle;

    public string? ProgressMessage { get; } = progressMessage;

    public TaskWorkflowChangeKind Kind { get; } = kind;
}