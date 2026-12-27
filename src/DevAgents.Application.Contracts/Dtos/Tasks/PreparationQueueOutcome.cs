// -----------------------------------------------------------------------
// <copyright file="PreparationQueueOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record PreparationQueueOutcome(
    Guid RequestId,
    string ProjectName,
    PreparationStatus Status,
    int TaskCount,
    string? Diagnostic,
    DateTimeOffset FinishedAt);