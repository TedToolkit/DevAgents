// -----------------------------------------------------------------------
// <copyright file="IssueSyncState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public enum IssueSyncState
{
    Pending = 0,

    Fresh = 1,

    Stale = 2,

    Unavailable = 3,

    Disconnected = 4,
}