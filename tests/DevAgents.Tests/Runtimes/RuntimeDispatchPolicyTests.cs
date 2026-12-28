// -----------------------------------------------------------------------
// <copyright file="RuntimeDispatchPolicyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

namespace DevAgents.Tests;

internal sealed class RuntimeDispatchPolicyTests
{
    /// <summary>Only establishes an automatic or interactive dispatch when the actual route and usage evidence satisfy policy.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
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
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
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
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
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

    /// <summary>User-managed external runtimes require explicit acknowledgment and skip first-party quota gating.</summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous unit test.</returns>
    [Test]
    [Arguments(false, false, true, false)]
    [Arguments(true, false, true, true)]
    [Arguments(true, false, false, true)]
    [Arguments(true, true, false, true)]
    public async Task UserManagedExternalRuntimeRequiresExplicitAcknowledgmentAsync(
        bool acknowledged, bool passengerAvailable, bool interactive, bool allowed)
    {
        var profileId = Guid.NewGuid();
        var profile = new RuntimeAccountProfile(
            profileId,
            RuntimeKind.Acp,
            BillingMode: RuntimeBillingMode.UserManaged,
            DisplayName: "Pi",
            Executable: "pi-acp",
            UserManagedBillingAcknowledged: acknowledged);
        var snapshot = new RuntimeSnapshot(
            RuntimeKind.Acp,
            RuntimeConnection.Connected,
            passengerAvailable,
            $"acp:{profileId:N}",
            "pi-acp",
            ObservationState.Current,
            RuntimeFixture.ObservedAt,
            [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
            null,
            profileId,
            "Pi",
            true,
            RuntimeBillingMode.UserManaged,
            RuntimeCapabilities.ExternalAcpDefault);
        var preference = new RuntimePreference(
            RuntimeKind.Acp,
            SelectedProfileId: profileId,
            Profiles: [profile,]);
        var reason = RuntimeDispatchPolicy.Evaluate(snapshot, preference, interactive, profile: profile);
        await Assert.That(reason is null).IsEqualTo(allowed);
    }
}