// -----------------------------------------------------------------------
// <copyright file="PreparedTaskStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum PreparedTaskStatus
{
    Backlog = 0,

    Ready = 1,

    Blocked = 2,

    Paused = 3,

    Cancelled = 4,

    NeedsConfirmation = 5,

    Done = 6,
}