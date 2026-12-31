// -----------------------------------------------------------------------
// <copyright file="TaskDisplayStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskDisplayStatus
{
    Backlog = 0,

    Queued = 1,

    Running = 2,

    NeedsInput = 3,

    Blocked = 4,

    Paused = 5,

    Failed = 6,

    Cancelled = 7,

    NeedsConfirmation = 8,

    Done = 9,

    Delivering = 10,
}