// -----------------------------------------------------------------------
// <copyright file="SingleInstanceCoordinatorTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Infrastructure.Desktop;

using Microsoft.Extensions.Logging.Abstractions;

namespace DevAgents.Tests;

internal sealed class SingleInstanceCoordinatorTests
{
    [Test]
    public async Task PrimaryAcquiresAndSecondaryActivatesExistingInstanceAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-single-{Guid.NewGuid():N}");
        try
        {
            var coordinator = new LocalSingleInstanceCoordinator(
                new SingleInstanceOptions(root, "DevAgents.Tests.Primary"),
                NullLogger<LocalSingleInstanceCoordinator>.Instance);

            using var primary = coordinator.TryAcquireOrActivate();
            await Assert.That(primary.IsPrimary).IsTrue();

            var activations = 0;
            using var firstActivation = new ManualResetEventSlim(false);
            using var secondActivation = new ManualResetEventSlim(false);
            primary.ActivationRequested += (_, _) =>
            {
                var count = Interlocked.Increment(ref activations);
                if (count == 1)
                {
                    firstActivation.Set();
                }
                else if (count == 2)
                {
                    secondActivation.Set();
                }
            };

            using var secondaryOne = coordinator.TryAcquireOrActivate();
            await Assert.That(secondaryOne.IsPrimary).IsFalse();
            await Assert.That(firstActivation.Wait(TimeSpan.FromSeconds(3))).IsTrue();

            using var secondaryTwo = coordinator.TryAcquireOrActivate();
            await Assert.That(secondaryTwo.IsPrimary).IsFalse();
            await Assert.That(secondActivation.Wait(TimeSpan.FromSeconds(3))).IsTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task DisposingPrimaryAllowsNextInstanceToAcquireImmediatelyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-single-dispose-{Guid.NewGuid():N}");
        try
        {
            var coordinator = new LocalSingleInstanceCoordinator(
                new SingleInstanceOptions(root, "DevAgents.Tests.Dispose"),
                NullLogger<LocalSingleInstanceCoordinator>.Instance);

            var primary = coordinator.TryAcquireOrActivate();
            await Assert.That(primary.IsPrimary).IsTrue();
            primary.Dispose();

            using var successor = coordinator.TryAcquireOrActivate();
            await Assert.That(successor.IsPrimary).IsTrue();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task RetryWindowAcquiresAfterExitingLockIsReleasedAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-single-retry-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var lockPath = Path.Combine(root, "desktop-instance.lock");
            var exitingLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            await using (exitingLock.ConfigureAwait(false))
            {
                var coordinator = new LocalSingleInstanceCoordinator(
                    new SingleInstanceOptions(
                        root,
                        "DevAgents.Tests.Retry",
                        AcquireRetryWindow: TimeSpan.FromSeconds(3),
                        ActivationTimeout: TimeSpan.FromMilliseconds(150)),
                    NullLogger<LocalSingleInstanceCoordinator>.Instance);

                var releaseTask = Task.Run(async () =>
                {
                    await Task.Delay(200).ConfigureAwait(false);
                    await exitingLock.DisposeAsync().ConfigureAwait(false);
                });

                using var successor = await Task.Run(() => coordinator.TryAcquireOrActivate()).ConfigureAwait(false);
                await releaseTask.ConfigureAwait(false);
                await Assert.That(successor.IsPrimary).IsTrue();
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    public async Task DistinctStateDirectoriesAreIndependentAsync()
    {
        var rootA = Path.Combine(Path.GetTempPath(), $"devagents-single-a-{Guid.NewGuid():N}");
        var rootB = Path.Combine(Path.GetTempPath(), $"devagents-single-b-{Guid.NewGuid():N}");
        try
        {
            var coordinatorA = new LocalSingleInstanceCoordinator(
                new SingleInstanceOptions(rootA, "DevAgents.Tests.A"),
                NullLogger<LocalSingleInstanceCoordinator>.Instance);
            var coordinatorB = new LocalSingleInstanceCoordinator(
                new SingleInstanceOptions(rootB, "DevAgents.Tests.B"),
                NullLogger<LocalSingleInstanceCoordinator>.Instance);

            using var leaseA = coordinatorA.TryAcquireOrActivate();
            using var leaseB = coordinatorB.TryAcquireOrActivate();
            await Assert.That(leaseA.IsPrimary).IsTrue();
            await Assert.That(leaseB.IsPrimary).IsTrue();
        }
        finally
        {
            if (Directory.Exists(rootA))
            {
                Directory.Delete(rootA, true);
            }

            if (Directory.Exists(rootB))
            {
                Directory.Delete(rootB, true);
            }
        }
    }
}