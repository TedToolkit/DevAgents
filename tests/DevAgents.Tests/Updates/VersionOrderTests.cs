// -----------------------------------------------------------------------
// <copyright file="VersionOrderTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Updates;

namespace DevAgents.Tests.Updates;

internal sealed class VersionOrderTests
{
    [Test]
    public async Task ComparesFourPartDailyAndSemVerVersionsDeterministicallyAsync()
    {
        var order = VersionOrder.Instance;

        await Assert.That(order.Compare("2026.12.21.0", "2026.12.21")).IsEqualTo(0);
        await Assert.That(order.Compare("2026.12.21.40", "2026.12.21.0")).IsGreaterThan(0);
        await Assert.That(order.Compare("2026.12.22.1", "2026.12.21.99")).IsGreaterThan(0);
        await Assert.That(order.Compare("2026.12.22.0+abc123", "2026.12.22.0")).IsEqualTo(0);
        await Assert.That(order.Compare("2026.12.22.0-beta.2", "2026.12.22.0-beta.10")).IsLessThan(0);
        await Assert.That(order.Compare("2026.12.22.0", "2026.12.22.0-rc.1")).IsGreaterThan(0);
        await Assert.That(VersionOrder.IsPrerelease("2026.12.22.0-rc.1+sha")).IsTrue();
        await Assert.That(VersionOrder.IsPrerelease("2026.12.22.0+sha")).IsFalse();
        await Assert.That(VersionOrder.ToVelopackVersion("2026.12.23.1")).IsEqualTo("2026.1223.1");
        await Assert.That(VersionOrder.ToVelopackVersion("2026.1.5.0")).IsEqualTo("2026.105.0");
        await Assert.That(VersionOrder.ToVelopackVersion("2026.12.21.40")).IsEqualTo("2026.1221.40");
        await Assert.That(VersionOrder.ToVelopackVersion("0.1.0.0")).IsEqualTo("0.100.0");
        await Assert.That(VersionOrder.ToVelopackVersion("2026.12.23.1-rc.1+abc")).IsEqualTo("2026.1223.1-rc.1");
        await Assert.That(VersionOrder.ToVelopackVersion("2026.12.25.0-nightly")).IsEqualTo("2026.1225.0-nightly");
        await Assert.That(VersionOrder.IsPrerelease("2026.12.25.0-nightly")).IsTrue();
        await Assert.That(order.Compare("2026.12.25.0", "2026.12.25.0-nightly")).IsGreaterThan(0);
        await Assert.That(order.Compare("2026.12.25.1-nightly", "2026.12.25.0")).IsGreaterThan(0);
        await Assert.That(VersionOrder.ToVelopackVersion("1.2.3")).IsEqualTo("1.2.3");
        await Assert.That(VersionOrder.ToVelopackVersion("0.1.0")).IsEqualTo("0.1.0");
        await Assert.That(VersionOrder.ToVelopackVersion("0.2.0-rc.1")).IsEqualTo("0.2.0-rc.1");
        await Assert.That(order.Compare("0.1.1", "0.1.0")).IsGreaterThan(0);
        await Assert.That(order.Compare("0.2.0", "0.1.9")).IsGreaterThan(0);
        await Assert.That(order.Compare("0.2.0", "0.2.0-rc.1")).IsGreaterThan(0);
        await Assert.That(order.Compare("0.2.0-rc.2", "0.2.0-rc.10")).IsLessThan(0);
        await Assert.That(order.Compare(
            VersionOrder.ToVelopackVersion("2026.12.23.1"),
            VersionOrder.ToVelopackVersion("2026.12.23.0"))).IsGreaterThan(0);
        await Assert.That(order.Compare(
            VersionOrder.ToVelopackVersion("2026.12.24.0"),
            VersionOrder.ToVelopackVersion("2026.12.23.99"))).IsGreaterThan(0);
    }
}