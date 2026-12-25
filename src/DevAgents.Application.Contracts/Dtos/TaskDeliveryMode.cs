// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryMode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskDeliveryMode
{
    DirectCommit = 0,

    PullRequest = 1,

    PullRequestSquashMerge = 2,

    PullRequestMerge = 3,
}