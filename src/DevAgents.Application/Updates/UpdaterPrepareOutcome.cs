// -----------------------------------------------------------------------
// <copyright file="UpdaterPrepareOutcome.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Updates;

public sealed record UpdaterPrepareOutcome(UpdaterPrepareStatus Status, string? Message)
{
    public static UpdaterPrepareOutcome Ready(string? message = null)
    {
        return new(UpdaterPrepareStatus.Ready, message);
    }

    public static UpdaterPrepareOutcome Unavailable(string message)
    {
        return new(UpdaterPrepareStatus.Unavailable, message);
    }

    public static UpdaterPrepareOutcome Failed(string message)
    {
        return new(UpdaterPrepareStatus.Failed, message);
    }
}