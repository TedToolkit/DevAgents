// -----------------------------------------------------------------------
// <copyright file="RuntimeServiceTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;

namespace DevAgents.Tests;

internal sealed class RuntimeServiceTests
{
    [Test]
    public async Task UnassignedAgentUsesTheActiveModelBeforeItReturnsAsync()
    {
        var fixture = new RuntimeFixture() { Preference = new(RuntimeKind.Codex, "model-a", "high"), };
        using var service = fixture.CreateService();
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var workflow = fixture.CreateWorkflow(service);
        var executor = workflow.PreviewExecutor(null);
        await Assert.That(executor.Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(executor.ModelId).IsEqualTo("model-a");
        await Assert.That(executor.ReasoningEffort).IsEqualTo("high");
        await Assert.That(fixture.RunCalls).IsEqualTo(0);
    }

    [Test]
    public async Task MissingRoleModelRefreshesTheCatalogBeforeRejectingTheTaskAsync()
    {
        var fixture = new RuntimeFixture();
        var available = fixture.Snapshot;
        fixture.Snapshot = available with { Models = [], };
        using var service = fixture.CreateService();
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var inspections = fixture.InspectCalls;
        fixture.Snapshot = available;
        var role = new AgentRoleAssignment(AgentRole.Planning, Runtime: RuntimeKind.Codex, ModelId: "model-a");
        var request = await service.PrepareRunAsync(Environment.CurrentDirectory, "Plan", null, null,
            CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(fixture.InspectCalls).IsEqualTo(inspections + 1);
        await Assert.That(request.Preference.ModelId).IsEqualTo("model-a");
    }

    /// <summary>Preserves a saved explicit model after its removal and refuses new dispatch.</summary>
    [Test]
    public async Task MissingSavedModelIsRetainedAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService();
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
        using var service = fixture.CreateService();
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
        using var service = fixture.CreateService();
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(state.PreferenceError).IsNotNull();
        await Assert.That(state.CanRunManually).IsFalse();
    }

    /// <summary>Stale observations from a prior account cannot appear as the newly connected account's values.</summary>
    [Test]
    public async Task AccountChangeDiscardsPreviousDataAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService();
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
        using var service = fixture.CreateService();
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
        using var service = fixture.CreateService();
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
        using var service = fixture.CreateService(clock);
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
        using var service = fixture.CreateService();
        var workflow = fixture.CreateWorkflow(service);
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

    /// <summary>Discovers multiple registered runtimes and switches active preference cleanly between them.</summary>
    [Test]
    public async Task MultipleRuntimesRefreshAndSwitchPreferenceAsync()
    {
        var codex = new RuntimeFixture();
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini);
        using var service = codex.CreateService(extraRuntimes: [gemini,]);

        var initial = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(initial.AllRuntimes.Count).IsEqualTo(2);
        await Assert.That(initial.Snapshot.Runtime).IsEqualTo(RuntimeKind.Codex);

        var switched = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Gemini, "gemini-2.5-pro"), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(switched.Snapshot.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(switched.CanRunManually).IsTrue();
        await Assert.That(switched.AllRuntimes.Select(item => item.Runtime)).Contains(RuntimeKind.Codex);
        await Assert.That(switched.AllRuntimes.Select(item => item.Runtime)).Contains(RuntimeKind.Gemini);
    }

    [Test]
    public async Task RefreshPublishesEachRuntimeAsItCompletesAsync()
    {
        var fixture = new RuntimeFixture();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini, gate);
        using var service = fixture.CreateService(extraRuntimes: [gemini,]);

        var firstReady = new TaskCompletionSource<RuntimeSettingsState>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Changed += (_, args) =>
        {
            var codex = args.State.AllRuntimes.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex);
            var gem = args.State.AllRuntimes.FirstOrDefault(item => item.Runtime == RuntimeKind.Gemini);
            if (codex?.Connection != RuntimeConnection.Connected || gem?.Connection != RuntimeConnection.Unknown)
            {
                return;
            }

            firstReady.TrySetResult(args.State);
        };

        var refreshTask = service.RefreshAsync(CancellationToken.None);
        var incrementalState = await firstReady.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(incrementalState.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Codex).Connection)
            .IsEqualTo(RuntimeConnection.Connected);
        await Assert.That(incrementalState.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Gemini).Connection)
            .IsEqualTo(RuntimeConnection.Unknown);

        gate.SetResult();
        var finalState = await refreshTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await Assert.That(finalState.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Gemini).Connection)
            .IsEqualTo(RuntimeConnection.Connected);
    }

    [Test]
    public async Task UsageRefreshIntervalIsConfigurableAndRejectsNegativeValuesAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService();
        var updated = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, UsageRefreshIntervalSeconds: 120),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(updated.PreferenceError).IsNull();
        await Assert.That(updated.Preference.EffectiveUsageRefreshIntervalSeconds).IsEqualTo(120);

        var invalid = await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, UsageRefreshIntervalSeconds: -1),
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(invalid.PreferenceError).IsNotNull();
        await Assert.That(invalid.Preference.EffectiveUsageRefreshIntervalSeconds).IsEqualTo(120);
    }

    [Test]
    public async Task CachedKnownProfilesAppearAsRegisteredLoadingBeforeRefreshAsync()
    {
        var codexId = new Guid("11111111-1111-1111-1111-111111111111");
        var fixture = new RuntimeFixture()
        {
            KnownProfiles =
            [
                new RuntimeAccountProfile(codexId, RuntimeKind.Codex, null, true, "user@example.com", "prolite"),
            ],
        };
        using var service = fixture.CreateService();
        var initial = service.State.AllRuntimes.Single(item => item.ProfileId == codexId);
        await Assert.That(initial.Connection).IsEqualTo(RuntimeConnection.Unknown);
        await Assert.That(initial.IsRegistered).IsTrue();
        await Assert.That(initial.AccountName).IsEqualTo("user@example.com");
        await Assert.That(initial.Plan).IsEqualTo("prolite");
    }

    [Test]
    public async Task PrepareRunUsesCachedFreshSnapshotWithoutReinspectingAllProfilesAsync()
    {
        var fixture = new RuntimeFixture();
        var secondaryGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini, secondaryGate);
        var clock = new RuntimeTestClock(RuntimeFixture.ObservedAt);
        using var service = fixture.CreateService(clock, extraRuntimes: [gemini,]);

        var refreshTask = service.RefreshProfileAsync(
            service.State.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Codex).ProfileId!.Value,
            CancellationToken.None);
        var refreshed = await refreshTask.ConfigureAwait(false);
        await Assert.That(refreshed.CanRunManually).IsTrue();
        await Assert.That(fixture.InspectCalls).IsEqualTo(1);

        var request = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Prompt", null, null, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(request.Preference.Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(fixture.InspectCalls).IsEqualTo(1);
        secondaryGate.TrySetResult();
    }

    [Test]
    public async Task SetPreferenceDoesNotWaitForSlowProfileInspectionAsync()
    {
        var fixture = new RuntimeFixture() { InspectionGate = new(TaskCreationOptions.RunContinuationsAsynchronously), };
        using var service = fixture.CreateService();
        var refreshTask = service.RefreshAsync(CancellationToken.None);

        var setPreferenceTask = service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, "model-a", "low"), CancellationToken.None);
        var completed = await setPreferenceTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        await Assert.That(completed.Preference.ReasoningEffort).IsEqualTo("low");

        fixture.InspectionGate.TrySetResult();
        await refreshTask.ConfigureAwait(false);
    }

    [Test]
    public async Task RoleAssignmentFallsBackWhenPrimaryExhaustedAndPrefersIncludedOverCreditsAsync()
    {
        var codex = new RuntimeFixture();
        codex.Snapshot = codex.Snapshot with
        {
            Usage = codex.Snapshot.Usage with
            {
                OrdinaryUsageAllowed = false,
                PaidFallbackExcluded = false,
                Credits = new(true, false, 50m, true),
            },
        };
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini);
        using var service = codex.CreateService(extraRuntimes: [gemini,]);
        await service.SetPreferenceAsync(
            new RuntimePreference(RuntimeKind.Codex, AllowCreditsOverage: true),
            CancellationToken.None).ConfigureAwait(false);

        var assignment = new AgentRoleAssignment(
            AgentRole.Developer,
            Runtime: RuntimeKind.Codex,
            ModelId: "model-a",
            Fallbacks:
            [
                new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),
            ]);

        var request = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Implement feature", null, null, CancellationToken.None, assignment)
            .ConfigureAwait(false);

        await Assert.That(request.Preference.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(request.Preference.ModelId).IsEqualTo("gemini-2.5-pro");
    }

    [Test]
    public async Task WorkflowRetriesNextCandidateWhenPrimaryHitsMidRunUsageLimitAsync()
    {
        var codex = new RuntimeFixture();
        codex.Result = codex.Result with { Status = AgentRunStatus.UsageLimited, IsPartial = true, };
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini);
        using var service = codex.CreateService(extraRuntimes: [gemini,]);
        var workflow = codex.CreateWorkflow(service, extraRuntimes: [gemini,]);

        var assignment = new AgentRoleAssignment(
            AgentRole.Prepare,
            Runtime: RuntimeKind.Codex,
            ModelId: "model-a",
            Fallbacks:
            [
                new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),
            ]);

        var result = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "Plan task", null, null, null, CancellationToken.None, roleAssignment: assignment)
            .ConfigureAwait(false);

        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(result.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(result.ModelId).IsEqualTo("gemini-2.5-pro");
    }

    /// <summary>An optional preference selects a role's own Gemini model without changing the saved chain.</summary>
    [Test]
    public async Task PreferredProviderRespectsRoleModelsAndFallbacksAsync()
    {
        var codex = new RuntimeFixture();
        using var service = codex.CreateService(extraRuntimes: [new SecondaryRuntime(RuntimeKind.Gemini),]);
        var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex, ModelId: "model-a",
            Fallbacks: [new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),]);
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var preference = new RuntimePreference(Priority: new(RuntimeKind.Gemini));
        await service.SetPreferenceAsync(preference, CancellationToken.None).ConfigureAwait(false);

        var run = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Develop", null, null, CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(run.Preference.ModelId).IsEqualTo("gemini-2.5-pro");
        await Assert.That(role.ResolveCandidates()[0].Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(service.PreviewAssignment(role)?.Selection.ModelId).IsEqualTo(run.Preference.ModelId);
        var reviewer = role with { Role = AgentRole.Reviewer, Fallbacks = null, };
        await Assert.That(service.PreviewAssignment(reviewer)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
    }

    /// <summary>The role order stays authoritative even immediately before a quota reset.</summary>
    [Test]
    [Arguments(120, 20)]
    [Arguments(20, 120)]
    [Arguments(20, 20)]
    [Arguments(120, 0)]
    public async Task ClearingPreferenceRestoresEachRoleOrderAsync(int codexMinutes, int geminiMinutes)
    {
        var codex = new RuntimeFixture();
        var now = RuntimeFixture.ObservedAt;
        codex.Snapshot = codex.Snapshot with
        {
            Usage = codex.Snapshot.Usage with { Windows = [new("codex", "Short", 60, 300, now.AddMinutes(codexMinutes)),], },
        };
        var shortWindow = new UsageWindow("Gemini models", "Short", 60, 300, now.AddMinutes(geminiMinutes));
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini) { Windows = [shortWindow,], };
        using var service = codex.CreateService(extraRuntimes: [gemini,]);
        var role = new AgentRoleAssignment(AgentRole.Prepare, Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro",
            Fallbacks: [new(Runtime: RuntimeKind.Codex, ModelId: "model-a", ReasoningEffort: "high"),]);
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await service.SetPreferenceAsync(new(Priority: new(RuntimeKind.Codex)), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        await service.SetPreferenceAsync(new(), CancellationToken.None).ConfigureAwait(false);
        var run = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Plan", null, null, CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(run.Preference.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Gemini);
    }

    /// <summary>A missing selected account never silently changes into another account on the same provider.</summary>
    [Test]
    public async Task UnavailableProfileCannotBorrowAnotherAccountAsync()
    {
        var fixture = new RuntimeFixture();
        using var service = fixture.CreateService(extraRuntimes: [new SecondaryRuntime(RuntimeKind.Gemini),]);
        var role = new AgentRoleAssignment(AgentRole.Developer, Guid.NewGuid(), RuntimeKind.Codex, "model-a",
            Fallbacks: [new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),]);
        await service.SetPreferenceAsync(new(Priority: new(RuntimeKind.Codex)), CancellationToken.None)
            .ConfigureAwait(false);
        var run = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Run", null, null, CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(run.Preference.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(fixture.InspectCalls).IsEqualTo(0);
    }

    /// <summary>Temporary priority is limited to one account and reset, including when restarting offline.</summary>
    [Test]
    public async Task TemporaryPriorityExpiresWithoutRefreshAsync()
    {
        var codex = new RuntimeFixture();
        var now = RuntimeFixture.ObservedAt;
        var clock = new RuntimeTestClock(now);
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini);
        using var service = codex.CreateService(clock, extraRuntimes: [gemini,]);
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var profileId = state.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Gemini).ProfileId!.Value;
        var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex, ModelId: "model-a",
            Fallbacks: [new(profileId, RuntimeKind.Gemini, "gemini-2.5-pro"),]);
        var pin = new PreferredUsageWindow(profileId, "gemini", "Daily Quota", now.AddHours(12));
        var priority = new ProviderPriority(RuntimeKind.Codex, pin);
        await Assert.That(service.PreviewAssignment(role, pin with { ProfileId = Guid.NewGuid(), })?.IsTemporary).IsFalse();
        await Assert.That(service.PreviewAssignment(role, pin with { Name = "Weekly", })?.IsTemporary).IsFalse();
        await service.SetPreferenceAsync(new(Priority: priority), CancellationToken.None).ConfigureAwait(false);
        using var reopened = codex.CreateService(clock, extraRuntimes: [gemini,]);
        var run = await reopened.PrepareRunAsync(
            Environment.CurrentDirectory, "Run", null, null, CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(run.Preference.Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(reopened.PreviewAssignment(role)?.IsTemporary).IsTrue();
        await reopened.RecordUsageLimitAsync(RuntimeKind.Gemini, "gemini-account", profileId).ConfigureAwait(false);
        gemini.UsageState = ObservationState.Unknown;
        await reopened.RefreshProfileAsync(profileId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(reopened.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        clock.Advance(TimeSpan.FromHours(12));
        await Assert.That(reopened.State.Preference.Priority?.Temporary).IsNull();
        using var expired = codex.CreateService(clock, extraRuntimes: [gemini,]);
        await Assert.That(expired.State.Preference.Priority?.Temporary).IsNull();
    }

    /// <summary>Unrelated, exhausted, stale and unobserved groups cannot promote an otherwise eligible role.</summary>
    [Test]
    public async Task OnlyCurrentApplicableRemainingWindowsPromoteAsync()
    {
        var now = RuntimeFixture.ObservedAt;
        var codex = new RuntimeFixture();
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini);
        using var service = codex.CreateService(extraRuntimes: [gemini,]);
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var id = state.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Gemini).ProfileId!.Value;
        var pin = new PreferredUsageWindow(id, "Gemini", "5h", now.AddMinutes(10));
        await service.SetPreferenceAsync(new(Priority: new(Temporary: pin)), CancellationToken.None).ConfigureAwait(false);
        var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex,
            Fallbacks: [new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),]);
        var soon = new UsageWindow("Gemini", "5h", 60, 300, now.AddMinutes(10));
        gemini.Windows = [soon, new("Gemini", "Week", 100, 10080, now.AddDays(2)),];
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        gemini.Windows = [soon with { Bucket = "Claude", },];
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        gemini.Windows = [soon,];
        gemini.UsageState = ObservationState.Stale;
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        gemini.UsageState = ObservationState.Unknown;
        gemini.Windows = [];
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
    }

    /// <summary>A promoted fallback hitting its usage limit retries the original first entry exactly once.</summary>
    [Test]
    public async Task PromotedCandidateRetriesByOriginalIndexAsync()
    {
        var codex = new RuntimeFixture();
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini) { Outcome = AgentRunStatus.UsageLimited, };
        using var service = codex.CreateService(extraRuntimes: [gemini,]);
        await service.SetPreferenceAsync(new(Priority: new(RuntimeKind.Gemini)), CancellationToken.None)
            .ConfigureAwait(false);
        var workflow = codex.CreateWorkflow(service, extraRuntimes: [gemini,]);
        var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex, ModelId: "model-a",
            Fallbacks: [new(Runtime: RuntimeKind.Gemini, ModelId: "gemini-2.5-pro"),]);
        var result = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "Run", null, null, null, CancellationToken.None, roleAssignment: role).ConfigureAwait(false);
        await Assert.That(gemini.Attempts).IsEqualTo(1);
        await Assert.That(result.Runtime).IsEqualTo(RuntimeKind.Codex);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
    }

    [Test]
    [Arguments("gemini-2.5-pro", "claude-opus")]
    [Arguments("claude-opus", "gemini-2.5-pro")]
    public async Task GeminiPoolsFailOverIndependentlyBeforeCodexAsync(string first, string second)
    {
        var codex = new RuntimeFixture();
        var now = RuntimeFixture.ObservedAt;
        var clock = new RuntimeTestClock(now);
        var gemini = new SecondaryRuntime(RuntimeKind.Gemini)
        {
            LimitedModel = first,
            Windows =
            [
                new("Gemini Models", "5h", 13, 300, now.AddHours(1)),
                new("Gemini Models", "Weekly", 25, 10080, now.AddDays(2)),
                new("Claude and GPT models", "5h", 25, 300, now.AddHours(1)),
                new("Claude and GPT models", "Weekly", 15, 10080, now.AddDays(2)),
            ],
        };
        using var service = codex.CreateService(clock, null, gemini);
        var state = await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var id = state.AllRuntimes.Single(item => item.Runtime == RuntimeKind.Gemini).ProfileId;
        var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex, ModelId: "model-a",
            Fallbacks: [new(id, RuntimeKind.Gemini, first), new(id, RuntimeKind.Gemini, second),]);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);
        await service.SetPreferenceAsync(new(Priority: new(RuntimeKind.Gemini)), CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.ModelId).IsEqualTo(first);
        var workflow = codex.CreateWorkflow(service, extraRuntimes: [gemini,]);
        var result = await workflow.AnalyzeAsync(
            Environment.CurrentDirectory, "Run", null, null, null, CancellationToken.None, roleAssignment: role).ConfigureAwait(false);
        await Assert.That(result.ModelId).IsEqualTo(second);
        await Assert.That(result.Status).IsEqualTo(AgentRunStatus.Completed);
        await Assert.That(gemini.Attempts).IsEqualTo(2);
        await Assert.That(codex.RunCalls).IsEqualTo(0);
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.ModelId).IsEqualTo(second);
        await service.RecordUsageLimitAsync(RuntimeKind.Gemini, "gemini-account", id, second).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.Runtime).IsEqualTo(RuntimeKind.Codex);

        clock.Advance(TimeSpan.FromSeconds(5));
        gemini.ObservedAt = clock.GetUtcNow();
        var firstPool = RuntimeUsage.PoolForModel(RuntimeKind.Gemini, first);
        gemini.Windows = gemini.Windows.Select(item => RuntimeUsage.PoolForBucket(item.Bucket) == firstPool && item.Name == "Weekly"
            ? item with { UsedPercent = 100, } : item).ToArray();
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var run = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "Run", null, null, CancellationToken.None, role).ConfigureAwait(false);
        await Assert.That(run.Preference.ModelId).IsEqualTo(second);
        await Assert.That(run.Preference.AllowCreditsOverage).IsFalse();
        gemini.Windows = gemini.Windows.Select(item => item with { UsedPercent = 0, }).ToArray();
        await service.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        await Assert.That(service.PreviewAssignment(role)?.Selection.ModelId).IsEqualTo(first);
    }

    private sealed class SecondaryRuntime(RuntimeKind kind, TaskCompletionSource? inspectionGate = null) : IAgentRuntime
    {
        public string? LimitedModel { get; init; }

        public DateTimeOffset ObservedAt { get; set; } = RuntimeFixture.ObservedAt;

        public IReadOnlyList<UsageWindow>? Windows { get; set; }

        public ObservationState UsageState { get; set; } = ObservationState.Current;

        public AgentRunStatus Outcome { get; init; } = AgentRunStatus.Completed;

        public int Attempts { get; private set; }

        public event EventHandler? CapabilitiesChanged
        {
            add
            {
            }

            remove
            {
            }
        }

        public RuntimeKind Kind
        {
            get
            {
                return kind;
            }
        }

        public async Task<RuntimeSnapshot> InspectAsync(
            string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
        {
            if (inspectionGate is not null)
            {
                await inspectionGate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            return new RuntimeSnapshot(
                kind,
                RuntimeConnection.Connected,
                "gemini-account",
                "dev@example.com",
                ObservationState.Current,
                RuntimeFixture.ObservedAt,
                [new RuntimeModel("gemini-2.5-pro", "Gemini 2.5 Pro", [], null, true), new("claude-opus", "Claude", [], null, false),],
                new RuntimeUsage(UsageState, ObservedAt,
                    Windows ?? [new UsageWindow("gemini", "Daily Quota", 15, 1440, RuntimeFixture.ObservedAt.AddHours(12)),],
                    true, true, RuntimeFixture.ObservedAt),
                null);
        }

        public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
        {
            return InspectAsync(Environment.CurrentDirectory, null, cancellationToken);
        }

        public Task<AgentRunResult> RunReadOnlyAsync(
            AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
        {
            Attempts++;
            return Task.FromResult(new AgentRunResult(kind, request.Preference.ModelId, null, "gem-session", "turn-1",
                LimitedModel is not null && request.Preference.ModelId == LimitedModel ? AgentRunStatus.UsageLimited : Outcome,
                false, "ok", [], null));
        }
    }

    private sealed class CapturedBrowser : IProgress<Uri>
    {
        public Uri? Url { get; private set; }

        public void Report(Uri value)
        {
            Url = value;
        }
    }

    /// <summary>External ACP profiles can be saved, inspected, and removed without phantom defaults, and subscription exhaustion never falls back to user-managed profiles.</summary>
    [Test]
    public async Task ExternalAcpProfileSavesAndNeverReceivesSilentSubscriptionFallbackAsync()
    {
        var fixture = new RuntimeFixture();
        fixture.Snapshot = fixture.Snapshot with
        {
            Usage = fixture.Snapshot.Usage with { OrdinaryUsageAllowed = false, PaidFallbackExcluded = true, },
        };
        var acpAdapter = new FakeAcpRuntime();
        using var service = fixture.CreateService(extraRuntimes: acpAdapter);

        // No default ACP profile is created automatically.
        await Assert.That(service.State.AllRuntimes.Any(item => item.Runtime == RuntimeKind.Acp)).IsFalse();

        var saved = await service.SaveExternalProfileAsync(
            new RuntimeAccountProfile(
                Guid.Empty,
                RuntimeKind.Acp,
                BillingMode: RuntimeBillingMode.UserManaged,
                DisplayName: "Pi",
                Executable: "pi-acp",
                Arguments: ["--stdio",],
                UserManagedBillingAcknowledged: true),
            CancellationToken.None).ConfigureAwait(false);

        await Assert.That(saved.Snapshot.Runtime).IsEqualTo(RuntimeKind.Acp);
        await Assert.That(saved.Snapshot.Connection).IsEqualTo(RuntimeConnection.Connected);
        await Assert.That(saved.CanRunManually).IsTrue();
        await Assert.That(saved.CanRunAutomatically).IsTrue();
        await Assert.That(acpAdapter.LastInspectedProfile?.Executable).IsEqualTo("pi-acp");

        // Switch active selection back to exhausted Codex; automatic fallback must NOT route to UserManaged ACP.
        var codexId = saved.AllRuntimes.First(item => item.Runtime == RuntimeKind.Codex).ProfileId!.Value;
        await service.SetPreferenceAsync(
            saved.Preference with { Runtime = RuntimeKind.Codex, SelectedProfileId = codexId, },
            CancellationToken.None).ConfigureAwait(false);
        await Assert.That(() =>
            service.PrepareRunAsync(Environment.CurrentDirectory, "hello", null, null, CancellationToken.None))
            .Throws<InvalidOperationException>();

        // Explicit role candidate chain CAN route to UserManaged ACP and forwards Profile.
        var acpProfileId = saved.Snapshot.ProfileId!.Value;
        var explicitAssignment = new AgentRoleAssignment(
            AgentRole.Chat,
            acpProfileId,
            RuntimeKind.Acp,
            null,
            null,
            [new AgentModelSelection(acpProfileId, RuntimeKind.Acp, null, null),]);
        var explicitRun = await service.PrepareRunAsync(
            Environment.CurrentDirectory, "hello", null, null, CancellationToken.None, explicitAssignment)
            .ConfigureAwait(false);
        await Assert.That(explicitRun.Preference.Runtime).IsEqualTo(RuntimeKind.Acp);
        await Assert.That(explicitRun.Profile?.Executable).IsEqualTo("pi-acp");

        // Removing the ACP profile does not recreate a default ACP profile.
        var afterRemove = await service.RemoveProfileAsync(acpProfileId, CancellationToken.None).ConfigureAwait(false);
        await Assert.That(afterRemove.AllRuntimes.Any(item => item.Runtime == RuntimeKind.Acp)).IsFalse();
    }

    private sealed class FakeAcpRuntime : IAgentRuntime
    {
        public event EventHandler? CapabilitiesChanged
        {
            add
            {
            }

            remove
            {
            }
        }

        public RuntimeKind Kind
        {
            get
            {
                return RuntimeKind.Acp;
            }
        }

        public RuntimeAccountProfile? LastInspectedProfile { get; private set; }

        public Task<RuntimeSnapshot> InspectAsync(
            string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
        {
            return Task.FromResult(new RuntimeSnapshot(
                RuntimeKind.Acp,
                RuntimeConnection.Connected,
                "acp:fake",
                "ACP",
                ObservationState.Current,
                RuntimeFixture.ObservedAt,
                [],
                new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
                null,
                BillingMode: RuntimeBillingMode.UserManaged,
                Capabilities: RuntimeCapabilities.ExternalAcpDefault));
        }

        public Task<RuntimeSnapshot> InspectAsync(
            RuntimeAccountProfile profile, string workingDirectory, string? credentialVariable, CancellationToken cancellationToken)
        {
            LastInspectedProfile = profile;
            return Task.FromResult(new RuntimeSnapshot(
                RuntimeKind.Acp,
                RuntimeConnection.Connected,
                $"acp:{profile.Id:N}",
                "pi-acp",
                ObservationState.Current,
                RuntimeFixture.ObservedAt,
                [],
                new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
                null,
                profile.Id,
                profile.DisplayName,
                true,
                RuntimeBillingMode.UserManaged,
                RuntimeCapabilities.ExternalAcpDefault));
        }

        public Task<RuntimeSnapshot> SignInAsync(IProgress<Uri> browser, CancellationToken cancellationToken)
        {
            return Task.FromException<RuntimeSnapshot>(new NotSupportedException());
        }

        public Task<AgentRunResult> RunReadOnlyAsync(
            AgentRunRequest request, IProgress<AgentRunEvent>? progress, CancellationToken cancellationToken)
        {
            return Task.FromResult(new AgentRunResult(RuntimeKind.Acp, request.Preference.ModelId, null, "acp-1", null,
                AgentRunStatus.Completed, false, "ok", [], null));
        }
    }
}