// -----------------------------------------------------------------------
// <copyright file="UiWorkScopeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class UiWorkScopeTests
{
    [Test]
    public async Task LeavingStartupDoesNotRestorePriorityTwiceAsync()
    {
        var thread = Thread.CurrentThread;
        var original = thread.Priority;
        if (!OperatingSystem.IsWindows() || original != ThreadPriority.Normal)
        {
            return;
        }

        ThreadPriority afterOpen;
        ThreadPriority afterExit;
        try
        {
            using (var scope = new UiWorkScope())
            {
                scope.Dispose();
                afterOpen = thread.Priority;
                thread.Priority = ThreadPriority.AboveNormal;
            }

            afterExit = thread.Priority;
        }
        finally
        {
            thread.Priority = original;
        }

        await Assert.That(afterOpen).IsEqualTo(original);
        await Assert.That(afterExit).IsEqualTo(ThreadPriority.AboveNormal);
    }

    [Test]
    public async Task NestedWorkRestoresTheOriginalThreadPriorityAsync()
    {
        var thread = Thread.CurrentThread;
        var original = thread.Priority;
        ThreadPriority outer;
        ThreadPriority nested;
        ThreadPriority resumed;
        using (new UiWorkScope())
        {
            outer = thread.Priority;
            using (new UiWorkScope())
            {
                nested = thread.Priority;
            }

            resumed = thread.Priority;
        }

        var restored = thread.Priority;
        await Assert.That(restored).IsEqualTo(original);
        await Assert.That(nested).IsEqualTo(outer);
        await Assert.That(resumed).IsEqualTo(outer);
        await Assert.That(outer).IsEqualTo(OperatingSystem.IsWindows() && original == ThreadPriority.Normal
            ? ThreadPriority.AboveNormal : original);
    }
}