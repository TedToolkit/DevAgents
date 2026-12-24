// -----------------------------------------------------------------------
// <copyright file="UpdaterPrepareStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public enum UpdaterPrepareStatus
{
    Ready = 0,

    Unavailable = 1,

    Failed = 2,
}