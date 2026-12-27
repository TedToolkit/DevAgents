// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowAttemptState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskWorkflowAttemptState
{
    Running = 0,

    Passed = 1,

    Failed = 2,

    Interrupted = 3,

    NeedsInput = 4,

    ChangesRequested = 5,
}