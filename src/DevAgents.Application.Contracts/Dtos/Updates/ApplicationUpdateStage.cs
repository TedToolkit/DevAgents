// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdateStage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum ApplicationUpdateStage
{
    Idle = 0,

    Checking = 1,

    UpToDate = 2,

    Available = 3,

    Downloading = 4,

    Ready = 5,

    Restarting = 6,

    Failed = 7,
}