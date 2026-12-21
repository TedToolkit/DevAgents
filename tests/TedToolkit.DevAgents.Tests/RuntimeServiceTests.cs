// -----------------------------------------------------------------------
// <copyright file="RuntimeServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Tests;

internal sealed class RuntimeServiceTests
{
    /// <summary>Preserves a saved explicit model after its removal and refuses new dispatch.</summary>
    [Test]
    public async Task MissingSavedModelIsRetainedAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var preference = new RuntimePreference(RuntimeKind.Codex, "model-a", "high");
        await service.SetPreferenceAsync(preference, CancellationToken.None).ConfigureAwait(false);
        fixture.Snapshot = fixture.Snapshot with { Models = [], };
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Preference).IsEqualTo(preference);
        await Assert.That(state.CanRunManually).IsFalse();
        await Assert.That(fixture.Preference).IsEqualTo(preference);
    }

    /// <summary>A failed write cannot silently substitute another profile.</summary>
    [Test]
    public async Task FailedPreferenceWritePreservesSelectionAsync()
    {
        var fixture = new RuntimeFixture() { Preference = new(RuntimeKind.Codex, "model-a", "high"), };
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.FailWrite = true;
        var state = await service.SetPreferenceAsync(new RuntimePreference(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Preference.ModelId).IsEqualTo("model-a");
        await Assert.That(state.PreferenceError).IsNotNull();
        await Assert.That(state.CanRunManually).IsFalse();
        fixture.FailWrite = false;
        state = await service.SetPreferenceAsync(new RuntimePreference(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.PreferenceError).IsNull();
        await Assert.That(fixture.Preference.ModelId).IsNull();
    }

    /// <summary>A corrupt or unreadable preference prevents dispatch until an explicit valid replacement is saved.</summary>
    [Test]
    public async Task FailedPreferenceReadBlocksDispatchAsync()
    {
        var fixture = new RuntimeFixture() { FailRead = true, };
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.PreferenceError).IsNotNull();
        await Assert.That(state.CanRunManually).IsFalse();
    }

    /// <summary>Stale observations from a prior account cannot appear as the newly connected account's values.</summary>
    [Test]
    public async Task AccountChangeDiscardsPreviousDataAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.Snapshot = fixture.Snapshot with
        {
            AccountKey = "account-b",
            Models = [],
            CatalogState = ObservationState.Unknown,
            CatalogObservedAt = null,
            Usage = new(ObservationState.Unknown, null, [], null, false),
        };
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Snapshot.Models.Count).IsEqualTo(0);
        await Assert.That(state.Snapshot.Usage.Windows.Count).IsEqualTo(0);
        await Assert.That(state.Snapshot.Usage.State).IsEqualTo(ObservationState.Unknown);
    }

    /// <summary>Fresh billing-cap evidence remains distinct from a failed quota-window observation.</summary>
    [Test]
    public async Task MissingWindowsDoNotEraseCurrentBillingEvidenceAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.Snapshot = fixture.Snapshot with
        {
            Usage = new(ObservationState.Unknown, RuntimeFixture.ObservedAt, [], null, true, RuntimeFixture.ObservedAt),
        };
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.CanRunManually).IsTrue();
        await Assert.That(state.CanRunAutomatically).IsFalse();
        await Assert.That(state.Snapshot.Usage.State).IsEqualTo(ObservationState.Stale);
    }

    /// <summary>Re-reads the real state after the native browser login has completed.</summary>
    [Test]
    public async Task SuccessfulSignInRefreshesSnapshotAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.Snapshot = fixture.Snapshot with { Connection = RuntimeConnection.SignInRequired, AccountKey = null, };
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var browser = new CapturedBrowser();
        var result = await service.SignInAsync(browser, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(browser.Url?.Host).IsEqualTo("auth.openai.com");
        await Assert.That(result.Snapshot.Connection).IsEqualTo(RuntimeConnection.Connected);
        await Assert.That(result.Snapshot.Models.Count).IsEqualTo(1);
    }

    /// <summary>Preference changes do not re-publish expired usage or model data as current.</summary>
    [Test]
    public async Task PreferenceChangeCannotRejuvenateStaleStateAsync()
    {
        var fixture = new RuntimeFixture();
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        using var service = new RuntimeService(fixture, fixture, clock);
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        clock.Advance(TimeSpan.FromMinutes(3));
        var state = await service.SetPreferenceAsync(new RuntimePreference(), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.Snapshot.CatalogState).IsEqualTo(ObservationState.Stale);
        await Assert.That(state.Snapshot.Usage.State).IsEqualTo(ObservationState.Stale);
        await Assert.That(state.CanRunManually).IsFalse();
    }

    /// <summary>Native exhaustion survives unknown observations and intervening accounts until affirmative recovery.</summary>
    [Test]
    public async Task UsageLimitRequiresAffirmativeRecoveryAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
        var workflow = new AgentWorkflow(fixture, service);
        fixture.Result = fixture.Result with { Status = AgentRunStatus.UsageLimited, IsPartial = true, };
        var first = await workflow.AnalyzeAsync(Environment.CurrentDirectory, "Read", null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(first.Status).IsEqualTo(AgentRunStatus.UsageLimited);
        await Assert.That(service.State.CanRunManually).IsFalse();
        fixture.Snapshot = RuntimeFixture.Available() with { AccountKey = "account-b", };
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        fixture.Snapshot = RuntimeFixture.Available();
        fixture.Snapshot = fixture.Snapshot with { Usage = fixture.Snapshot.Usage with { OrdinaryUsageAllowed = null, }, };
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.CanRunManually).IsFalse();
        await Assert.That(state.Snapshot.Usage.OrdinaryUsageAllowed).IsFalse();
        fixture.Snapshot = RuntimeFixture.Available();
        state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.CanRunManually).IsTrue();
    }

    private sealed class CapturedBrowser : IProgress<Uri>
    {
        public Uri? Url { get; private set; }

        public void Report(Uri value)
        {
            Url = value;
        }
    }
}