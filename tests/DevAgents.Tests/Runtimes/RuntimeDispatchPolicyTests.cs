// -----------------------------------------------------------------------
// <copyright file="RuntimeDispatchPolicyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

namespace DevAgents.Tests;

internal sealed class RuntimeDispatchPolicyTests
{
    /// <summary>Only establishes an automatic or interactive dispatch when the actual route and usage evidence satisfy policy.</summary>
    [Test]
    [Arguments(ObservationState.Current, true, true, true, true)]
    [Arguments(ObservationState.Current, true, true, false, true)]
    [Arguments(ObservationState.Current, true, false, true, true)]
    [Arguments(ObservationState.Current, true, false, false, true)]
    [Arguments(ObservationState.Unknown, null, true, true, true)]
    [Arguments(ObservationState.Unknown, null, true, false, false)]
    [Arguments(ObservationState.Stale, true, false, true, false)]
    [Arguments(ObservationState.Current, false, true, true, false)]
    public async Task UsageDeterminesDispatchAsync(
        ObservationState observation, bool? ordinary, bool protectedRoute, bool interactive, bool allowed)
    {
        var snapshot = RuntimeFixture.Available();
        snapshot = snapshot with
        {
            Usage = snapshot.Usage with { State = observation, OrdinaryUsageAllowed = ordinary, PaidFallbackExcluded = protectedRoute, },
        };
        var reason = RuntimeDispatchPolicy.Evaluate(snapshot, new RuntimePreference(), interactive);
        await Assert.That(reason is null).IsEqualTo(allowed);
    }

    /// <summary>Credits overage is opt-in when included usage is exhausted and requires usable account credits.</summary>
    [Test]
    [Arguments(false, true, true, true, false)]
    [Arguments(true, true, true, true, true)]
    [Arguments(true, true, false, true, false)]
    [Arguments(true, false, true, true, false)]
    [Arguments(true, true, true, false, true)]
    public async Task CreditsOverageDeterminesDispatchWhenIncludedQuotaExhaustedAsync(
        bool allowCreditsOverage, bool hasCredits, bool overageEnabled, bool interactive, bool allowed)
    {
        var snapshot = RuntimeFixture.Available();
        snapshot = snapshot with
        {
            Usage = snapshot.Usage with
            {
                State = ObservationState.Current,
                OrdinaryUsageAllowed = false,
                PaidFallbackExcluded = false,
                Credits = new(hasCredits, false, hasCredits ? 50m : 0m, overageEnabled),
            },
        };
        var reason = RuntimeDispatchPolicy.Evaluate(
            snapshot,
            new RuntimePreference(AllowCreditsOverage: allowCreditsOverage),
            interactive);
        await Assert.That(reason is null).IsEqualTo(allowed);
    }

    /// <summary>Unavailable explicit model and effort selections are preserved but rejected instead of silently replaced.</summary>
    [Test]
    [Arguments("model-a", "high", true)]
    [Arguments("model-a", "unsupported", false)]
    [Arguments("removed", null, false)]
    [Arguments(null, "high", true)]
    [Arguments(null, null, true)]
    public async Task SelectionDeterminesDispatchAsync(string? model, string? effort, bool allowed)
    {
        var snapshot = RuntimeFixture.Available();
        var reason = RuntimeDispatchPolicy.Evaluate(snapshot, new RuntimePreference(RuntimeKind.Codex, model, effort), true);
        await Assert.That(reason is null).IsEqualTo(allowed);
    }
}