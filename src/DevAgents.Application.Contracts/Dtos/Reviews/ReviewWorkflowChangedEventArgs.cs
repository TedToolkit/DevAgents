// -----------------------------------------------------------------------
// <copyright file="ReviewWorkflowChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed class ReviewWorkflowChangedEventArgs(
    Guid projectStateId,
    RepositoryIdentity project,
    int pullRequestNumber,
    ReviewExecutionStatus status,
    string? message = null) : EventArgs
{
    public Guid ProjectStateId { get; } = projectStateId;

    public RepositoryIdentity Project { get; } = project;

    public int PullRequestNumber { get; } = pullRequestNumber;

    public ReviewExecutionStatus Status { get; } = status;

    public string? Message { get; } = message;
}