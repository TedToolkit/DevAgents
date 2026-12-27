// -----------------------------------------------------------------------
// <copyright file="RuntimeTestClock.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Tests;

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