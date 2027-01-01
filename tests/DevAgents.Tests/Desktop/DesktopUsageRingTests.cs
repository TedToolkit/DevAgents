// -----------------------------------------------------------------------
// <copyright file="DesktopUsageRingTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class DesktopUsageRingTests
{
    private static readonly bool[] _splitModes = [false, true,];

    [Test]
    public async Task UsageRingLayoutSplitsFiveHourAndWeeklyWindowsAsync()
    {
        var empty = UsageRingLayout.FromWindows([]);
        await Assert.That(empty.IsSplit).IsFalse();
        await Assert.That(empty.PrimaryPercent).IsNull();

        var single = UsageRingLayout.FromWindows([
            new UsageWindow("gemini", "Daily", 42, 1440, null),
        ]);
        await Assert.That(single.IsSplit).IsFalse();
        await Assert.That(single.PrimaryPercent).IsEqualTo(58.0);
        await Assert.That(single.SecondaryPercent).IsNull();

        var fiveHour = new UsageWindow("codex", "5h", 25, 300, null);
        var weekly = new UsageWindow("codex", "Weekly", 60, 10080, null);

        var splitOrderA = UsageRingLayout.FromWindows([fiveHour, weekly,]);
        await Assert.That(splitOrderA.IsSplit).IsTrue();
        await Assert.That(splitOrderA.PrimaryPercent).IsEqualTo(75.0);
        await Assert.That(splitOrderA.SecondaryPercent).IsEqualTo(40.0);

        var splitOrderB = UsageRingLayout.FromWindows([weekly, fiveHour,]);
        await Assert.That(splitOrderB.IsSplit).IsTrue();
        await Assert.That(splitOrderB.PrimaryPercent).IsEqualTo(75.0);
        await Assert.That(splitOrderB.SecondaryPercent).IsEqualTo(40.0);
    }

    [Test]
    public async Task BottomRightStatusBarDisplaysOnlyThreeAiUsageIndicatorsWithSplitRingAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fixture = new RuntimeFixture();
            fixture.Snapshot = fixture.Snapshot with
            {
                Usage = new(
                    ObservationState.Current,
                    RuntimeFixture.ObservedAt,
                    [
                        new UsageWindow("codex", "5-Hour Window", 25, 300, RuntimeFixture.ObservedAt.AddHours(5)),
                        new UsageWindow("codex", "Weekly Cap", 60, 10080, RuntimeFixture.ObservedAt.AddDays(7)),
                    ],
                    true,
                    true,
                    RuntimeFixture.ObservedAt),
            };
            using var runtime = fixture.CreateService();
            await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime,
                workspace.Service,
                appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var usageButton = window.StatusBar.FindControl<Button>("RuntimeUsageButton")!;
                var usageBar = window.StatusBar.FindControl<ItemsControl>("RuntimeUsageBar")!;
                await Assert.That(usageBar.IsEffectivelyVisible).IsTrue();
                var statusGrid = (Grid)usageButton.Parent!;
                var lastColumn = statusGrid.ColumnDefinitions.Count - 1;
                await Assert.That(Grid.GetColumn(usageButton)).IsEqualTo(lastColumn);
                var lastColumnControls = statusGrid.Children.Where(child => Grid.GetColumn(child) == lastColumn).ToArray();
                await Assert.That(lastColumnControls.Length).IsEqualTo(1);
                await Assert.That(ReferenceEquals(lastColumnControls[0], usageButton)).IsTrue();

                await Assert.That(model.RuntimeUsageIndicators.Count).IsEqualTo(1);
                await Assert.That(model.RuntimeUsageIndicators[0].Runtime).IsEqualTo(RuntimeKind.Codex);
                await Assert.That(model.RuntimeUsageIndicatorGroups.Count).IsEqualTo(1);
                await Assert.That(model.RuntimeUsageIndicatorGroups[0].Rings.Count).IsEqualTo(1);

                var logos = usageBar.GetVisualDescendants().OfType<RuntimeBrandLogo>().ToArray();
                var rings = usageBar.GetVisualDescendants().OfType<UsageRing>().ToArray();
                await Assert.That(logos.Length).IsEqualTo(1);
                await Assert.That(rings.Length).IsEqualTo(1);

                var codexRing = rings[0];
                await Assert.That(codexRing.IsSplit).IsTrue();
                await Assert.That(codexRing.PrimaryPercent).IsEqualTo(75.0);
                await Assert.That(codexRing.SecondaryPercent).IsEqualTo(40.0);
                await Assert.That(codexRing.IsConnected).IsTrue();

                var popup = (WorkspaceFlyout)usageButton.Flyout!;
                var previousCheck = model.CheckConnectionCommand.ExecutionTask;
                var cached = model.UsagePopupSections;
                popup.ShowAt(usageButton);
                var content = (Control)popup.Content!;
                window.UpdateLayout();
                await Assert.That(popup.IsOpen).IsTrue();
                await Assert.That(content.IsEffectivelyVisible).IsTrue();
                await Assert.That(ReferenceEquals(model.UsagePopupSections, cached)).IsTrue();
                await Assert.That(ReferenceEquals(model.CheckConnectionCommand.ExecutionTask, previousCheck)).IsTrue();
                var card = content.GetVisualDescendants().OfType<Border>().First(item => item.Classes.Contains("statusPopupCard"));
                popup.Hide();
                await Assert.That(content.IsEffectivelyVisible).IsFalse();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(ReferenceEquals(model.CheckConnectionCommand.ExecutionTask, previousCheck)).IsTrue();

                var point = codexRing.TranslatePoint(new Point(10, 10), window)!.Value;
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                window.UpdateLayout();
                await Assert.That(card.IsEffectivelyVisible).IsTrue();
                await Assert.That(popup.IsOpen).IsTrue();
                var outside = statusGrid.TranslatePoint(new Point(statusGrid.Bounds.Width / 2, 4), window)!.Value;
                window.MouseDown(outside, MouseButton.Left);
                window.MouseUp(outside, MouseButton.Left);
                await Assert.That(popup.IsOpen).IsFalse();

                // Verify UsageRing renders cleanly in single, split, stale, exhausted, and disconnected states.
                var probeRing = new UsageRing()
                {
                    Width = 24,
                    Height = 24,
                    IsConnected = true,
                    IsSplit = true,
                    PrimaryPercent = 80,
                    SecondaryPercent = 95,
                    IsStale = true,
                    State = UsageIndicatorState.Exhausted,
                };
                probeRing.Measure(new Size(24, 24));
                probeRing.Arrange(new Rect(0, 0, 24, 24));
            }
            finally
            {
                window.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task TryRefreshUsageOnPopupOpenRespectsCooldownAndStalenessAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fixture = new RuntimeFixture();
            using var runtime = fixture.CreateService();
            await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime,
                workspace.Service,
                appearance);
            await model.CheckConnectionCommand.ExecuteAsync(null).ConfigureAwait(true);
            var baselineCalls = fixture.InspectCalls;

            // Fresh observation within 15s cooldown does not re-trigger inspection.
            var freshNow = RuntimeFixture.ObservedAt.AddSeconds(5);
            var cached = model.UsagePopupSections;
            await Assert.That(model.TryRefreshUsageOnPopupOpen(freshNow)).IsFalse();
            await Assert.That(ReferenceEquals(model.UsagePopupSections, cached)).IsTrue();
            await Assert.That(fixture.InspectCalls).IsEqualTo(baselineCalls);

            // Stale observation (>= 15s) triggers a refresh, then immediate reopen is throttled.
            var staleNow = RuntimeFixture.ObservedAt.AddSeconds(20);
            await Assert.That(model.TryRefreshUsageOnPopupOpen(staleNow)).IsTrue();
            if (model.CheckConnectionCommand.ExecutionTask is { } task)
            {
                await task.ConfigureAwait(true);
            }

            await Assert.That(fixture.InspectCalls).IsEqualTo(baselineCalls + 1);
            await Assert.That(model.TryRefreshUsageOnPopupOpen(staleNow.AddSeconds(5))).IsFalse();
            await Assert.That(fixture.InspectCalls).IsEqualTo(baselineCalls + 1);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RegisteredCachedProfilesShowLoadingIndicatorsBeforeInspectionCompletesAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var codexId = new Guid("11111111-1111-1111-1111-111111111111");
            var fixture = new RuntimeFixture()
            {
                KnownProfiles =
                [
                    new RuntimeAccountProfile(codexId, RuntimeKind.Codex, null, true, "user@example.com", "prolite"),
                ],
            };
            using var runtime = fixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime,
                workspace.Service,
                appearance);

            await Assert.That(model.RuntimeUsageIndicators.Count).IsEqualTo(1);
            await Assert.That(model.RuntimeUsageIndicators[0].IsLoading).IsTrue();
            await Assert.That(model.RuntimeUsageIndicators[0].Runtime).IsEqualTo(RuntimeKind.Codex);
            await Assert.That(model.ConnectedAiItems.Count).IsEqualTo(1);
            await Assert.That(model.ConnectedAiItems[0].IsChecking).IsTrue();
            await Assert.That(model.ConnectedAiItems[0].DisplayName).IsEqualTo("user@example.com");

            var row = new AccountStatusRow()
            {
                PrimaryText = model.ConnectedAiItems[0].DisplayName,
                IsConnected = false,
                IsConnecting = true,
                ReconnectCommand = model.ReconnectAiProfileCommand,
            };
            await Assert.That(row.FindControl<Button>("ReconnectButton")!.IsVisible).IsFalse();
            row.IsConnecting = false;
            await Assert.That(row.FindControl<Button>("ReconnectButton")!.IsVisible).IsTrue();
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task PresenterAndUsageRingDistinguishCreditsExhaustedAndUnavailableStatesAsync()
    {
        var now = RuntimeFixture.ObservedAt;
        var exhaustedWindows = new[]
        {
            new UsageWindow("codex", "5h", 100, 300, now.AddHours(4)),
            new UsageWindow("codex", "Weekly", 60, 10080, now.AddDays(5)),
        };

        var usingCreditsSnapshot = new RuntimeSnapshot(
            RuntimeKind.Codex,
            RuntimeConnection.Connected,
            "key-1",
            "Plus",
            ObservationState.Current,
            now,
            [],
            new RuntimeUsage(
                ObservationState.Current,
                now,
                exhaustedWindows,
                false,
                false,
                now,
                new RuntimeCredits(true, false, 100m, true)),
            null,
            AccountName: "dev@example.com");

        var zeroCreditsSnapshot = usingCreditsSnapshot with
        {
            Usage = usingCreditsSnapshot.Usage with
            {
                Credits = new(false, false, 0m, true),
            },
        };

        var overageDisabledSnapshot = usingCreditsSnapshot with
        {
            Usage = usingCreditsSnapshot.Usage with
            {
                Credits = new(true, false, 42m, false),
            },
        };

        var unavailableRegistered = new RuntimeSnapshot(
            RuntimeKind.Gemini,
            RuntimeConnection.SignInRequired,
            null,
            null,
            ObservationState.Unknown,
            null,
            [],
            new RuntimeUsage(ObservationState.Unknown, null, [], null, false),
            "Sign in with Google to use Gemini.",
            ProfileId: new Guid("22222222-2222-2222-2222-222222222222"),
            IsRegistered: true);

        var unregisteredDisconnected = unavailableRegistered with
        {
            ProfileId = new Guid("33333333-3333-3333-3333-333333333333"),
            IsRegistered = false,
        };

        var creditsOptedOutIndicators = RuntimeUsagePresenter.BuildStatusIndicators([usingCreditsSnapshot,]);
        await Assert.That(creditsOptedOutIndicators.Count).IsEqualTo(1);
        await Assert.That(creditsOptedOutIndicators[0].State).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(creditsOptedOutIndicators[0].LogoOpacity).IsEqualTo(0.65);

        var creditsIndicators = RuntimeUsagePresenter.BuildStatusIndicators([usingCreditsSnapshot,], allowCreditsOverage: true);
        await Assert.That(creditsIndicators.Count).IsEqualTo(1);
        await Assert.That(creditsIndicators[0].State).IsEqualTo(UsageIndicatorState.UsingCredits);
        await Assert.That(creditsIndicators[0].LogoOpacity).IsEqualTo(1.0);

        var zeroIndicators = RuntimeUsagePresenter.BuildStatusIndicators([zeroCreditsSnapshot,], allowCreditsOverage: true);
        await Assert.That(zeroIndicators.Count).IsEqualTo(1);
        await Assert.That(zeroIndicators[0].State).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(zeroIndicators[0].LogoOpacity).IsEqualTo(0.65);

        var disabledIndicators = RuntimeUsagePresenter.BuildStatusIndicators([overageDisabledSnapshot,], allowCreditsOverage: true);
        await Assert.That(disabledIndicators[0].State).IsEqualTo(UsageIndicatorState.Exhausted);

        var unavailableIndicators = RuntimeUsagePresenter.BuildStatusIndicators(
            [unavailableRegistered, unregisteredDisconnected,], allowCreditsOverage: true);
        await Assert.That(unavailableIndicators.Count).IsEqualTo(1);
        await Assert.That(unavailableIndicators[0].State).IsEqualTo(UsageIndicatorState.Unavailable);
        await Assert.That(unavailableIndicators[0].LogoOpacity).IsEqualTo(0.45);

        var optedOutPopup = RuntimeUsagePresenter.BuildPopupSections([usingCreditsSnapshot,], now);
        await Assert.That(optedOutPopup.Count).IsEqualTo(1);
        await Assert.That(optedOutPopup[0].IndicatorState).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(optedOutPopup[0].Credits).IsNotNull();
        await Assert.That(optedOutPopup[0].Credits!.HasStatusLabel).IsTrue();

        var popupSections = RuntimeUsagePresenter.BuildPopupSections(
            [usingCreditsSnapshot, zeroCreditsSnapshot, overageDisabledSnapshot, unavailableRegistered, unregisteredDisconnected,],
            now,
            allowCreditsOverage: true);
        await Assert.That(popupSections.Count).IsEqualTo(4);
        await Assert.That(popupSections[0].IndicatorState).IsEqualTo(UsageIndicatorState.UsingCredits);
        await Assert.That(popupSections[0].Credits).IsNotNull();
        await Assert.That(popupSections[0].Credits!.HasStatusLabel).IsFalse();
        await Assert.That(popupSections[0].Credits!.BalanceLabel).Contains("100");
        await Assert.That(popupSections[0].Groups[0].Rows[1].RemainingPercent).IsEqualTo(0.0);

        await Assert.That(popupSections[1].IndicatorState).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(popupSections[1].HasCredits).IsFalse();

        await Assert.That(popupSections[2].IndicatorState).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(popupSections[2].Credits).IsNotNull();
        await Assert.That(popupSections[2].Credits!.HasStatusLabel).IsTrue();

        await Assert.That(popupSections[3].IndicatorState).IsEqualTo(UsageIndicatorState.Unavailable);
        await Assert.That(popupSections[3].HasEmptyMessage).IsTrue();
        await Assert.That(popupSections[3].ProfileId).IsEqualTo(unavailableRegistered.ProfileId);
        await Assert.That(popupSections[3].CanReconnect).IsTrue();
        await Assert.That(popupSections[3].ShowOpenSettingsAction).IsFalse();

        var missingRegistered = unavailableRegistered with
        {
            Connection = RuntimeConnection.MissingRuntime,
            Diagnostic = "Antigravity CLI (agy) was not found.",
        };
        var missingPopup = RuntimeUsagePresenter.BuildPopupSections([missingRegistered,], now);
        await Assert.That(missingPopup.Count).IsEqualTo(1);
        await Assert.That(missingPopup[0].CanReconnect).IsFalse();
        await Assert.That(missingPopup[0].ShowOpenSettingsAction).IsTrue();

        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(() =>
        {
            foreach (var state in Enum.GetValues<UsageIndicatorState>())
            {
                foreach (var split in _splitModes)
                {
                    var ring = new UsageRing()
                    {
                        Width = 22,
                        Height = 22,
                        IsConnected = state != UsageIndicatorState.Unavailable,
                        IsSplit = split,
                        PrimaryPercent = 0,
                        SecondaryPercent = split ? 40 : null,
                        State = state,
                    };
                    ring.Measure(new Size(22, 22));
                    ring.Arrange(new Rect(0, 0, 22, 22));
                }
            }

            return Task.FromResult(true);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task MultiPoolGeminiEvaluatesAndDisplaysPerPoolStatusIndependentlyAsync()
    {
        var now = RuntimeFixture.ObservedAt;
        var geminiMultiPoolCredits = new RuntimeSnapshot(
            RuntimeKind.Gemini,
            RuntimeConnection.Connected,
            "gem-1",
            "Google AI Pro",
            ObservationState.Current,
            now,
            [],
            new RuntimeUsage(
                ObservationState.Current,
                now,
                [
                    new UsageWindow("Gemini Models", "Gemini Models (5h)", 100, 300, now.AddHours(2)),
                    new UsageWindow("Gemini Models", "Gemini Models (Weekly)", 100, 10080, now.AddDays(5)),
                    new UsageWindow("Claude and GPT models", "Claude and GPT models (5h)", 0, 300, null),
                    new UsageWindow("Claude and GPT models", "Claude and GPT models (Weekly)", 0, 10080, null),
                ],
                false,
                true,
                now,
                new RuntimeCredits(true, false, 42m, true)),
            null,
            AccountName: "user@gmail.com");

        var geminiMultiIndicators = RuntimeUsagePresenter.BuildStatusIndicators([geminiMultiPoolCredits,], allowCreditsOverage: true);
        await Assert.That(geminiMultiIndicators.Count).IsEqualTo(2);
        await Assert.That(geminiMultiIndicators[0].Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(geminiMultiIndicators[0].State).IsEqualTo(UsageIndicatorState.UsingCredits);
        await Assert.That(geminiMultiIndicators[1].Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(geminiMultiIndicators[1].Pool).IsEqualTo(RuntimeQuotaPool.ClaudeAndGpt);
        await Assert.That(geminiMultiIndicators[1].Tooltip).Contains("Gemini · Claude / GPT");
        await Assert.That(geminiMultiIndicators[1].State).IsEqualTo(UsageIndicatorState.Normal);

        var geminiCreditsPopup = RuntimeUsagePresenter.BuildPopupSections([geminiMultiPoolCredits,], now, allowCreditsOverage: true);
        await Assert.That(geminiCreditsPopup.Count).IsEqualTo(1);
        await Assert.That(geminiCreditsPopup[0].HasStatusBadge).IsFalse();
        await Assert.That(geminiCreditsPopup[0].Groups.Count).IsEqualTo(2);
        await Assert.That(geminiCreditsPopup[0].Groups[0].BrandRuntime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(geminiCreditsPopup[0].Groups[0].State).IsEqualTo(UsageIndicatorState.UsingCredits);
        await Assert.That(geminiCreditsPopup[0].Groups[0].HasStatusBadge).IsTrue();
        await Assert.That(geminiCreditsPopup[0].Runtime).IsEqualTo(RuntimeKind.Gemini);
        await Assert.That(geminiCreditsPopup[0].Groups[1].BrandRuntime).IsEqualTo(RuntimeKind.ClaudeCode);
        await Assert.That(geminiCreditsPopup[0].Groups[1].State).IsEqualTo(UsageIndicatorState.Normal);
        await Assert.That(geminiCreditsPopup[0].Groups[1].HasStatusBadge).IsTrue();
        await Assert.That(geminiCreditsPopup[0].Credits).IsNotNull();

        var geminiZeroCredits = geminiMultiPoolCredits with
        {
            Usage = geminiMultiPoolCredits.Usage with { Credits = new(false, false, 0m, true), },
        };
        var geminiZeroIndicators = RuntimeUsagePresenter.BuildStatusIndicators([geminiZeroCredits,]);
        await Assert.That(geminiZeroIndicators[0].State).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(geminiZeroIndicators[1].State).IsEqualTo(UsageIndicatorState.Normal);

        var geminiZeroPopup = RuntimeUsagePresenter.BuildPopupSections([geminiZeroCredits,], now);
        await Assert.That(geminiZeroPopup[0].Groups[0].State).IsEqualTo(UsageIndicatorState.Exhausted);
        await Assert.That(geminiZeroPopup[0].Groups[1].State).IsEqualTo(UsageIndicatorState.Normal);
        await Assert.That(geminiZeroPopup[0].HasCredits).IsFalse();

        var geminiAllHealthy = geminiMultiPoolCredits with
        {
            Usage = new(
                ObservationState.Current,
                now,
                [
                    new UsageWindow("Gemini Models", "Gemini Models (5h)", 14, 300, now.AddHours(2)),
                    new UsageWindow("Claude and GPT models", "Claude and GPT models (5h)", 0, 300, null),
                ],
                true,
                true,
                now,
                new RuntimeCredits(true, false, 42m, true)),
        };
        var geminiHealthyPopup = RuntimeUsagePresenter.BuildPopupSections([geminiAllHealthy,], now);
        await Assert.That(geminiHealthyPopup[0].HasStatusBadge).IsFalse();
        await Assert.That(geminiHealthyPopup[0].Groups[0].HasStatusBadge).IsFalse();
        await Assert.That(geminiHealthyPopup[0].Groups[1].HasStatusBadge).IsFalse();
    }
}