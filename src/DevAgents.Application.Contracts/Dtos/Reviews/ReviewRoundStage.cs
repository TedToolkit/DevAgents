// -----------------------------------------------------------------------
// <copyright file="ReviewRoundStage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewRoundStage
{
    Synced = 0,

    RunningAiReview = 1,

    Triage = 2,

    Publishing = 3,

    Published = 4,

    Failed = 5,

    Queued = 6,

    Paused = 7,

    Cancelled = 8,
}