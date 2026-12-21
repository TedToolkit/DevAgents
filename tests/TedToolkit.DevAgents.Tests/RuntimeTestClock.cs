// -----------------------------------------------------------------------
// <copyright file="RuntimeTestClock.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Tests;

internal sealed class RuntimeTestClock(DateTimeOffset initial) : TimeProvider
{
    private DateTimeOffset _utc = initial;

    public override DateTimeOffset GetUtcNow()
    {
        return _utc;
    }

    public void Advance(in TimeSpan duration)
    {
        _utc += duration;
    }
}