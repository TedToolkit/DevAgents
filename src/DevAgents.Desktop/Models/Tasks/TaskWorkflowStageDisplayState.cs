// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageDisplayState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal enum TaskWorkflowStageDisplayState
{
    NotStarted = 0,

    Running = 1,

    Passed = 2,

    Failed = 3,

    NeedsInput = 4,

    Interrupted = 5,

    PendingRerun = 6,

    ChangesRequested = 7,
}