// -----------------------------------------------------------------------
// <copyright file="TaskPullRequestChecksState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Tasks;

public enum TaskPullRequestChecksState
{
    None = 0,

    Pending = 1,

    Passed = 2,

    Failed = 3,
}