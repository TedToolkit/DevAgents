// -----------------------------------------------------------------------
// <copyright file="PreparationStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum PreparationStatus
{
    Preparing = 0,

    Prepared = 1,

    NeedsInput = 2,

    Failed = 3,

    Interrupted = 4,

    NoAction = 5,
}