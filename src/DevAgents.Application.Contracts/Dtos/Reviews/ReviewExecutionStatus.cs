// -----------------------------------------------------------------------
// <copyright file="ReviewExecutionStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewExecutionStatus
{
    Idle = 0,

    Queued = 1,

    Running = 2,

    Paused = 3,

    ReadyForTriage = 4,

    Publishing = 5,

    Published = 6,

    Failed = 7,

    Cancelled = 8,
}