// -----------------------------------------------------------------------
// <copyright file="PreparationStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum PreparationStatus
{
    Preparing = 0,

    Prepared = 1,

    NeedsInput = 2,

    Failed = 3,

    Interrupted = 4,
}