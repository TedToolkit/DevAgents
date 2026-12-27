// -----------------------------------------------------------------------
// <copyright file="AgentRunStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum AgentRunStatus
{
    Completed = 0,

    Failed = 1,

    Canceled = 2,

    Interrupted = 3,

    Unknown = 4,

    UsageLimited = 5,
}