// -----------------------------------------------------------------------
// <copyright file="PreparationQueueOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationQueueOutcome(
    Guid RequestId,
    string ProjectName,
    PreparationStatus Status,
    int TaskCount,
    string? Diagnostic,
    DateTimeOffset FinishedAt,
    RepositoryIdentity? Project = null,
    IReadOnlyList<TaskIssueSelection>? Sources = null,
    Guid? ProjectStateId = null,
    IReadOnlyList<PreparationSourceOutcome>? SourceOutcomes = null);