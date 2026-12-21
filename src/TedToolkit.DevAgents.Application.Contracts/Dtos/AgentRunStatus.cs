// -----------------------------------------------------------------------
// <copyright file="AgentRunStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum AgentRunStatus
{
    Completed = 0,

    Failed = 1,

    Canceled = 2,

    Interrupted = 3,

    Unknown = 4,

    UsageLimited = 5,
}