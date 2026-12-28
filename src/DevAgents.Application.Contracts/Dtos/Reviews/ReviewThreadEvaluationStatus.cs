// -----------------------------------------------------------------------
// <copyright file="ReviewThreadEvaluationStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ReviewThreadEvaluationStatus
{
    Addressed = 0,

    StillOpen = 1,

    Uncertain = 2,
}