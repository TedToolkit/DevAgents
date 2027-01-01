// -----------------------------------------------------------------------
// <copyright file="PreparationQueueItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationQueueItem(
    Guid RequestId,
    string ProjectName,
    RepositoryIdentity Project,
    IReadOnlyList<TaskIssueSelection> Sources,
    bool Queue,
    TaskPreparationGranularity Granularity,
    bool IsRunning,
    DateTimeOffset EnqueuedAt,
    DateTimeOffset? StartedAt = null,
    PreparationStage Stage = PreparationStage.Waiting,
    Guid? ProjectStateId = null);