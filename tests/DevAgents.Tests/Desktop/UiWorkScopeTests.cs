// -----------------------------------------------------------------------
// <copyright file="UiWorkScopeTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Services;

namespace DevAgents.Tests;

internal sealed class UiWorkScopeTests
{
    [Test]
    public async Task ListScrollRestoresPriorityOnInputAndDetachAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var list = new ProjectRowList()
            {
                ItemsSource = Enumerable.Range(1, 100).ToArray(),
                ItemTemplate = new FuncDataTemplate<int>((_, _) => new Border() { Height = 30, }),
            };
            var viewer = new ScrollViewer() { Content = list, };
            var window = new Window() { Content = viewer, Width = 400, Height = 200, };
            var thread = Thread.CurrentThread;
            var original = thread.Priority;
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();
                viewer.Offset = new(0, 30);
                viewer.Offset = new(0, 60);
                var during = thread.Priority;
                Dispatcher.UIThread.RunJobs();
                var restored = thread.Priority;
                viewer.Offset = new(0, 90);
                viewer.Content = null;
                var detached = thread.Priority;
                Dispatcher.UIThread.RunJobs();

                await Assert.That(during).IsEqualTo(OperatingSystem.IsWindows() && original == ThreadPriority.Normal
                    ? ThreadPriority.AboveNormal : original);
                await Assert.That(restored).IsEqualTo(original);
                await Assert.That(detached).IsEqualTo(original);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RenderPriorityEndsWithBatchOrTimeoutAsync(bool complete)
    {
        var result = await Task.Factory.StartNew(() =>
        {
            var thread = Thread.CurrentThread;
            var original = thread.Priority;
            var batch = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var queue = new InteractiveFrame.RenderWork();
            var work = queue.RunAsync(batch.Task, thread);
            var during = thread.Priority;
            if (complete)
            {
                var latest = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                queue.RunAsync(latest.Task, thread).GetAwaiter().GetResult();
                batch.SetResult();
                latest.SetResult();
            }

            // Keep this dedicated test thread alive while the continuation restores its priority.
            work.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return (original, during, restored: thread.Priority);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);

        await Assert.That(result.during).IsEqualTo(OperatingSystem.IsWindows() && result.original == ThreadPriority.Normal
            ? ThreadPriority.AboveNormal : result.original);
        await Assert.That(result.restored).IsEqualTo(result.original);
    }

    [Test]
    public async Task RenderWorkAcceptsAnotherBurstAfterRestoringPriorityAsync()
    {
        var result = await Task.Factory.StartNew(() =>
        {
            var thread = Thread.CurrentThread;
            var original = thread.Priority;
            var queue = new InteractiveFrame.RenderWork();
            var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var active = queue.RunAsync(first.Task, thread);
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var posted = queue.RunAsync(second.Task, thread);
            var returned = posted.IsCompletedSuccessfully;
            first.SetResult();
            var covered = thread.Priority;
            second.SetResult();
            active.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();

            var between = thread.Priority;
            var third = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var next = queue.RunAsync(third.Task, thread);
            var resumed = thread.Priority;
            third.SetResult();
            next.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            return (original, returned, covered, between, resumed, restored: thread.Priority);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);

        var expected = OperatingSystem.IsWindows() && result.original == ThreadPriority.Normal
            ? ThreadPriority.AboveNormal : result.original;
        await Assert.That(result.returned).IsTrue();
        await Assert.That(result.covered).IsEqualTo(expected);
        await Assert.That(result.between).IsEqualTo(result.original);
        await Assert.That(result.resumed).IsEqualTo(expected);
        await Assert.That(result.restored).IsEqualTo(result.original);
    }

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