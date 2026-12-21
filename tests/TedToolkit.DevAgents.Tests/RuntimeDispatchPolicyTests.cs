// -----------------------------------------------------------------------
// <copyright file="RuntimeDispatchPolicyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Runtimes;

namespace TedToolkit.DevAgents.Tests;

internal sealed class RuntimeDispatchPolicyTests
{
    /// <summary>Only establishes an automatic or interactive dispatch when the actual route and usage evidence satisfy policy.</summary>
    [Test]
    [Arguments(ObservationState.Current, true, true, true, true)]
    [Arguments(ObservationState.Current, true, true, false, true)]
    [Arguments(ObservationState.Unknown, null, true, true, true)]
    [Arguments(ObservationState.Unknown, null, true, false, false)]
    [Arguments(ObservationState.Stale, true, false, true, false)]
    [Arguments(ObservationState.Current, true, false, true, false)]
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