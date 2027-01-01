// -----------------------------------------------------------------------
// <copyright file="UpdaterPrepareStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public enum UpdaterPrepareStatus
{
    Ready = 0,

    Unavailable = 1,

    Failed = 2,
}