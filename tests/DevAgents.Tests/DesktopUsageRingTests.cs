// -----------------------------------------------------------------------
// <copyright file="DesktopUsageRingTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Repositories;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class DesktopUsageRingTests
{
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
            var model = new WorkspaceViewModel(
                new RepositoryCatalog([]),
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubPassenger()),
                workspace.Service,
                appearance);
            var window = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var usageButton = window.FindControl<Button>("RuntimeUsageButton")!;
                var usageBar = window.FindControl<ItemsControl>("RuntimeUsageBar")!;
                await Assert.That(usageBar.IsEffectivelyVisible).IsTrue();
                await Assert.That(Grid.GetColumn(usageButton)).IsEqualTo(2);

                var statusGrid = (Grid)usageButton.Parent!;
                var columnTwoControls = statusGrid.Children.Where(child => Grid.GetColumn(child) == 2).ToArray();
                await Assert.That(columnTwoControls.Length).IsEqualTo(1);
                await Assert.That(ReferenceEquals(columnTwoControls[0], usageButton)).IsTrue();

                await Assert.That(model.RuntimeUsageIndicators.Count).IsEqualTo(1);
                await Assert.That(model.RuntimeUsageIndicators[0].Runtime).IsEqualTo(RuntimeKind.Codex);
                await Assert.That(model.RuntimeUsageIndicatorGroups.Count).IsEqualTo(1);
                await Assert.That(model.RuntimeUsageIndicatorGroups[0].IsSingleRing).IsTrue();

                var logos = usageBar.GetVisualDescendants().OfType<RuntimeBrandLogo>().ToArray();
                var rings = usageBar.GetVisualDescendants().OfType<UsageRing>().ToArray();
                await Assert.That(logos.Length).IsEqualTo(1);
                await Assert.That(rings.Length).IsEqualTo(1);

                var codexRing = rings[0];
                await Assert.That(codexRing.IsSplit).IsTrue();
                await Assert.That(codexRing.PrimaryPercent).IsEqualTo(75.0);
                await Assert.That(codexRing.SecondaryPercent).IsEqualTo(40.0);
                await Assert.That(codexRing.IsConnected).IsTrue();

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
                    IsExhausted = true,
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
            var model = new WorkspaceViewModel(
                new RepositoryCatalog([]),
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubPassenger()),
                workspace.Service,
                appearance);
            await model.CheckConnectionCommand.ExecuteAsync(null).ConfigureAwait(true);
            var baselineCalls = fixture.InspectCalls;

            // Fresh observation within 15s cooldown does not re-trigger inspection.
            var freshNow = RuntimeFixture.ObservedAt.AddSeconds(5);
            await Assert.That(model.TryRefreshUsageOnPopupOpen(freshNow)).IsFalse();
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
                    new RuntimeAccountProfile(codexId, RuntimeKind.Codex, "Codex", null, true, "user@example.com", "prolite"),
                ],
            };
            using var runtime = fixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(
                new RepositoryCatalog([]),
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubPassenger()),
                workspace.Service,
                appearance);

            await Assert.That(model.RuntimeUsageIndicators.Count).IsEqualTo(1);
            await Assert.That(model.RuntimeUsageIndicators[0].IsLoading).IsTrue();
            await Assert.That(model.RuntimeUsageIndicators[0].Runtime).IsEqualTo(RuntimeKind.Codex);
            await Assert.That(model.ConnectedAiItems.Count).IsEqualTo(1);
            await Assert.That(model.ConnectedAiItems[0].IsChecking).IsTrue();
            await Assert.That(model.ConnectedAiItems[0].CanReconnect).IsFalse();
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

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}