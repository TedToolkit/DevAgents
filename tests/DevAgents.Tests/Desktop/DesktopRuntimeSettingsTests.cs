// -----------------------------------------------------------------------
// <copyright file="DesktopRuntimeSettingsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Runtimes;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

internal sealed class DesktopRuntimeSettingsTests
{
    [Test]
    public async Task SettingsUpdateAfterRuntimeDiscoveryAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var fixture = new RuntimeFixture() { InspectionGate = gate, };
            using var runtime = fixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var workspaceFixture = new WorkspaceFixture();
            var workspace = workspaceFixture.Service;
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, workspace, appearance);
            var settings = new RuntimeSettingsView() { DataContext = model, };
            var window = new Window() { Content = settings, };
            window.Show();
            using var monitorCancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(monitorCancellation.Token);
            try
            {
                await Assert.That(model.IsCheckingRuntime).IsTrue();
                await Assert.That(model.CanRefreshRuntime).IsFalse();
                await Assert.That(model.AccountStatus).IsEqualTo("Checking Codex...");
                settings.SelectGeneral();
                Dispatcher.UIThread.RunJobs();

                var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                model.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName != nameof(WorkspaceViewModel.IsCheckingRuntime) || model.IsCheckingRuntime)
                    {
                        return;
                    }

                    updated.TrySetResult();
                };
                gate.SetResult();
                await updated.Task.WaitAsync(timeout.Token).ConfigureAwait(true);
                settings.SelectAi();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.AccountStatus).IsEqualTo("Connected · test");
                await Assert.That(model.CanRefreshRuntime).IsTrue();
                await Assert.That(model.ApplicationChatAgentRole.Providers[0].ModelOptions.Count).IsEqualTo(1);
                await Assert.That(model.ApplicationChatAgentRole.Providers[0].ModelOptions[0].ModelId).IsEqualTo("model-a");
                var profileCreditsToggle = settings.GetVisualDescendants().OfType<ToggleSwitch>()
                    .FirstOrDefault(toggle => toggle.DataContext is DevAgents.Desktop.Models.ConnectedAiItem);
                await Assert.That(profileCreditsToggle).IsNotNull();
                await Assert.That(profileCreditsToggle!.IsChecked).IsFalse();
                profileCreditsToggle.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                var updatedProfiles = runtime.State.Preference.Profiles;
                await Assert.That(updatedProfiles).IsNotNull();
                await Assert.That(updatedProfiles![0].AllowCreditsOverage).IsTrue();

                settings.SelectAgents();
                Dispatcher.UIThread.RunJobs();
                var roleEditors = settings.GetVisualDescendants().OfType<AgentRoleAssignmentEditor>().ToArray();
                await Assert.That(roleEditors.Length).IsEqualTo(5);
                await Assert.That(roleEditors.Select(editor => editor.DataContext).ToArray())
                    .IsEquivalentTo(new object?[]
                    {
                        model.ApplicationChatAgentRole,
                        model.ApplicationPrepareAgentRole,
                        model.ApplicationValidationAgentRole,
                        model.ApplicationDeveloperAgentRole,
                        model.ApplicationReviewerAgentRole,
                    });
                await Assert.That(fixture.InspectCalls).IsEqualTo(1);

                settings.SelectConnections();
                Dispatcher.UIThread.RunJobs();
                var connections = settings.GetVisualDescendants().OfType<WorkspaceConnectionView>().Single();
                await Assert.That(connections.FindControl<ItemsControl>("ConnectionSelector")).IsNotNull();
                await Assert.That(model.Browser.ShowConnectionEditor).IsFalse();
                model.Browser.NewConnectionCommand.Execute(null);
                await Assert.That(model.Browser.ShowConnectionEditor).IsTrue();
                await Assert.That(connections.FindControl<TextBox>("ConnectionToken")!.IsVisible).IsFalse();
                workspaceFixture.AccountNickname = "Personal";
                workspaceFixture.AccountAvatar = new byte[] { 1, 2, 3, };
                workspaceFixture.DeviceSignInToken = "fixture-token";
                await model.Browser.ConnectCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(workspaceFixture.DeviceSignInCalls).IsEqualTo(1);
                await Assert.That(workspace.State.Root).IsNull();
                await Assert.That(workspace.State.Connections.Single().DisplayName).IsEqualTo("Personal");
                var before = (await workspaceFixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(true))
                    .Connections.Single();
                await Assert.That(before.Profile?.Nickname).IsEqualTo("Personal");
                await Assert.That(before.Profile?.AvatarBase64).IsEqualTo("AQID");
                await Assert.That(model.Browser.ShowConnectionEditor).IsFalse();
                workspaceFixture.DeviceSignInToken = "replacement-token";
                await model.Browser.ReconnectCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(workspaceFixture.DeviceSignInCalls).IsEqualTo(2);
                var after = (await workspaceFixture.CatalogStore.ReadAsync(CancellationToken.None).ConfigureAwait(true))
                    .Connections.Single();
                await Assert.That(after.Id).IsEqualTo(before.Id);
                await Assert.That(after.CredentialId).IsNotEqualTo(before.CredentialId);
                model.Browser.ConnectionName = "Renamed";
                await model.Browser.RenameConnectionCommand.ExecuteAsync(null).ConfigureAwait(true);
                await Assert.That(workspace.State.Connections.Single().DisplayName).IsEqualTo("Renamed");
                Dispatcher.UIThread.RunJobs();
                var remove = connections.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "RemoveConnectionButton" && button.IsEffectivelyVisible);
                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var confirmation = window.GetVisualDescendants().OfType<ConfirmationDialog>().Single();
                await Assert.That(window.OwnedWindows.Count).IsEqualTo(0);
                await Assert.That(confirmation.FindControl<TextBlock>("ConfirmationMessage")!.Text).Contains("Renamed");
                confirmation.FindControl<Button>("CancelConfirmationButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(workspace.State.Connections.Count).IsEqualTo(1);

                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                confirmation = window.GetVisualDescendants().OfType<ConfirmationDialog>().Single();
                confirmation.FindControl<Button>("ConfirmActionButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await model.Browser.RemoveConnectionCommand.ExecutionTask!.WaitAsync(timeout.Token).ConfigureAwait(true);
                await Assert.That(workspace.State.Connections).IsEmpty();
            }
            finally
            {
                await monitorCancellation.CancelAsync().ConfigureAwait(true);
                await monitor.ConfigureAwait(true);
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RoleAssignmentPreservesAndReportsUnavailableSelectionsExplicitlyAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var available = RuntimeFixture.Available();
            var savedAssignment = new AgentRoleAssignment(
                AgentRole.Chat,
                available.ProfileId,
                RuntimeKind.Codex,
                "removed-model",
                "xhigh");
            var changeCount = 0;
            var vm = new AgentRoleAssignmentViewModel(AgentRole.Chat, () => changeCount++);

            vm.Load([available,], savedAssignment, null, canInherit: false, isControlEnabled: true);

            await Assert.That(changeCount).IsEqualTo(0);
            await Assert.That(vm.Providers.Any(item => item.HasUnavailableSelection)).IsTrue();
            await Assert.That(vm.Providers[0].HasStatusWarning).IsTrue();
            await Assert.That(vm.Providers[0].StatusWarningText).IsNotNull();
            await Assert.That(vm.Providers[0].ModelOptions[^1].IsUnavailable).IsTrue();
            await Assert.That(vm.Providers[0].ModelOptions[^1].Label).Contains("removed-model");
            await Assert.That(vm.Providers[0].EffortOptions[^1].IsUnavailable).IsTrue();
            await Assert.That(vm.Providers[0].EffortOptions[^1].Label).Contains("xhigh");

            var editor = new AgentRoleAssignmentEditor() { DataContext = vm, };
            await Assert.That(editor.FindControl<TextBlock>("UnavailableSelectionWarningText")).IsNull();

            var preserved = vm.ToOverride();
            await Assert.That(preserved).IsNotNull();
            await Assert.That(preserved!.ModelId).IsEqualTo("removed-model");
            await Assert.That(preserved.ReasoningEffort).IsEqualTo("xhigh");

            var restored = available with
            {
                Models =
                [
                    .. available.Models,
                    new("removed-model", "Restored Model", ["low", "xhigh",], "low", false),
                ],
            };
            vm.Load([restored,], preserved, null, canInherit: false, isControlEnabled: true);
            await Assert.That(vm.Providers.Any(item => item.HasUnavailableSelection)).IsFalse();

            var missingProfile = new AgentRoleAssignment(AgentRole.Prepare, Guid.NewGuid(), RuntimeKind.Gemini, "gemini-2.5-pro");
            vm.Load([available,], missingProfile, null, canInherit: false, isControlEnabled: true);
            await Assert.That(vm.Providers.Any(item => item.HasUnavailableSelection)).IsTrue();
            await Assert.That(vm.Providers[0].SelectedModel!.Profile.IsUnavailable).IsTrue();
            var preservedMissingProfile = vm.ToOverride();
            await Assert.That(preservedMissingProfile?.ProfileId).IsEqualTo(missingProfile.ProfileId);
            await Assert.That(preservedMissingProfile?.ModelId).IsEqualTo("gemini-2.5-pro");

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Provider priority marks only the header and the space below the usage rings, and can be cleared.</summary>
    [Test]
    public async Task UsagePriorityCanBeSelectedAndCancelledAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var fixture = new RuntimeFixture();
            var now = DateTimeOffset.UtcNow;
            var reset = now.AddMinutes(25);
            fixture.Snapshot = fixture.Snapshot with
            {
                CatalogObservedAt = now,
                Usage = new(ObservationState.Current, now, [new("codex", "Short", 60, 300, reset),], true, true, now),
            };
            using var runtime = fixture.CreateService(new RuntimeTestClock(now));
            await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            using var model = new WorkspaceViewModel(new DesktopChatFixture(), runtime, workspace.Service, appearance);
            var settings = new RuntimeSettingsView() { DataContext = model, };
            settings.SelectAi();
            await Assert.That(settings.FindControl<ToggleSwitch>("UseProviderOrderToggle")).IsNull();
            await Assert.That(settings.FindControl<ItemsControl>("ProviderList")).IsNull();
            var shell = new MainWindow() { DataContext = model, };
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            shell.Closed += (_, _) => closed.TrySetResult();
            var usage = shell.StatusBar.FindControl<Button>("RuntimeUsageButton")!;
            var popup = (DevAgents.Desktop.Controls.WorkspaceFlyout)usage.Flyout!;

            shell.RequestedThemeVariant = ThemeVariant.Light;
            shell.Show();
            popup.ShowAt(usage);
            var panel = (Control)popup.Content!;
            try
            {
                Dispatcher.UIThread.RunJobs();
                shell.UpdateLayout();
                await Assert.That(panel.IsEffectivelyVisible).IsTrue();
                await Assert.That(shell.StatusBar.FindControl<TextBlock>("UsagePriorityMode")).IsNull();
                await Assert.That(model.RuntimeUsageIndicatorGroups.Single().IsPreferred).IsFalse();
                shell.UpdateLayout();
                var initialRing = usage.GetVisualDescendants().OfType<DevAgents.Desktop.Controls.UsageRing>().Single();
                var initialPosition = initialRing.TranslatePoint(default, usage)!.Value;
                var initialWidth = usage.Bounds.Width;
                var originalCard = panel.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("statusPopupCard"));
                var originalSurface = originalCard.Background;
                var move = panel.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.DataContext is RuntimeUsagePopupSection && button.IsEffectivelyVisible);
                move.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                shell.UpdateLayout();
                await Assert.That(model.UsagePopupSections.Single().IsPreferred).IsTrue();
                await Assert.That(model.RuntimeUsageIndicatorGroups.Single().IsPreferred).IsTrue();
                var selectedGroup = usage.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("usageGroup"));
                var line = selectedGroup.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("usagePriorityLine"));
                await Assert.That(line.IsEffectivelyVisible).IsTrue();
                await Assert.That(line.Bounds.Height).IsEqualTo(3);
                await Assert.That(line.CornerRadius).IsEqualTo(new CornerRadius(3, 3, 0, 0));
                await Assert.That(line.IsHitTestVisible).IsFalse();
                var footer = (Border)usage.Parent!.Parent!;
                var lineBottom = new Point(0, line.Bounds.Height);
                await Assert.That(line.TranslatePoint(lineBottom, footer)!.Value.Y).IsEqualTo(footer.Bounds.Height);
                foreach (var ancestor in line.GetVisualAncestors().Where(item => item.ClipToBounds))
                {
                    await Assert.That(line.TranslatePoint(lineBottom, ancestor)!.Value.Y).IsLessThanOrEqualTo(ancestor.Bounds.Height);
                }

                await Assert.That(line.Bounds.Width).IsEqualTo(12);
                await Assert.That(selectedGroup.Background).IsNull();
                await Assert.That(selectedGroup.Bounds.Width).IsEqualTo(22);
                await Assert.That(usage.Bounds.Width).IsEqualTo(initialWidth);
                var ring = usage.GetVisualDescendants().OfType<DevAgents.Desktop.Controls.UsageRing>().Single();
                await Assert.That(ring.Bounds.Size).IsEqualTo(new Size(22, 22));
                await Assert.That(ring.TranslatePoint(default, usage)!.Value).IsEqualTo(initialPosition);

                // The original 24-DIP content was centered between the footer's top divider and its bottom edge.
                var center = ring.TranslatePoint(new Point(0, ring.Bounds.Height / 2), footer)!.Value.Y;
                var lineCenter = line.TranslatePoint(new Point(line.Bounds.Width / 2, 0), footer)!.Value.X;
                await Assert.That(lineCenter).IsEqualTo(ring.TranslatePoint(new Point(ring.Bounds.Width / 2, 0), footer)!.Value.X);
                await Assert.That(center).IsEqualTo((footer.Bounds.Height + footer.BorderThickness.Top) / 2);
                await Assert.That(line.TranslatePoint(default, usage)!.Value.Y).IsGreaterThan(initialPosition.Y + ring.Bounds.Height);

                shell.UpdateLayout();
                var card = panel.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("statusPopupCard"));
                var header = card.GetVisualDescendants().OfType<Border>().Single(item => item.Classes.Contains("usageHeader"));
                await Assert.That(header.Classes.Contains("preferred")).IsTrue();
                await Assert.That(card.Background).IsEqualTo(originalSurface);
                await Assert.That(header.Bounds.Width).IsEqualTo(card.Bounds.Width - 2);
                var lightHeader = header.Background;
                var lightLine = line.Background;
                await Assert.That(lightHeader is Avalonia.Media.ISolidColorBrush).IsTrue();
                await Assert.That(lightHeader).IsNotEqualTo(card.Background);
                await Assert.That(lightLine is Avalonia.Media.ISolidColorBrush).IsTrue();
                await Assert.That(line.Child).IsNull();
                shell.RequestedThemeVariant = ThemeVariant.Dark;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(header.Background).IsNotEqualTo(lightHeader);
                await Assert.That(header.Background).IsNotEqualTo(card.Background);
                await Assert.That(line.Background).IsNotEqualTo(lightLine);

                var quota = panel.GetVisualDescendants().OfType<Grid>().Single(grid => grid.DataContext is RuntimeUsagePopupRow);
                await Assert.That(quota.ColumnDefinitions.Count).IsEqualTo(3);
                await Assert.That(quota.GetVisualDescendants().OfType<Button>().Any()).IsFalse();
                await Assert.That(quota.GetVisualDescendants().OfType<DevAgents.Desktop.Controls.UsageRing>().Single().IsEffectivelyVisible)
                    .IsTrue();

                // A temporary preference saved by an earlier version can still be cleared.
                var id = runtime.State.AllRuntimes.Single().ProfileId!.Value;
                var temporary = new PreferredUsageWindow(id, "codex", "Short", reset);
                var preference = runtime.State.Preference with { Priority = new(RuntimeKind.Codex, temporary), };
                model.RefreshUsagePresentation(await runtime.SetPreferenceAsync(preference, CancellationToken.None).ConfigureAwait(true));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(fixture.Preference.Priority?.Temporary?.ExpiresAt).IsEqualTo(reset);
                await Assert.That(model.TemporaryPriorityText).Contains("Short");
                await Assert.That(model.RuntimeUsageIndicatorGroups.Single().IsPreferred).IsTrue();
                await model.CancelTemporaryPriorityCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(fixture.Preference.Priority?.Temporary).IsNull();
                await Assert.That(fixture.Preference.Priority?.PreferredProvider).IsEqualTo(RuntimeKind.Codex);
                var selected = panel.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.DataContext is RuntimeUsagePopupSection { IsPreferred: true, } && button.IsEffectivelyVisible);
                selected.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                shell.UpdateLayout();
                await Assert.That(fixture.Preference.Priority).IsNull();
                await Assert.That(model.RuntimeUsageIndicatorGroups.Single().IsPreferred).IsFalse();
                await Assert.That(usage.GetVisualDescendants().OfType<Border>().Any(item => item.Classes.Contains("preferred"))).IsFalse();
                await Assert.That(usage.GetVisualDescendants().OfType<Border>()
                    .Any(item => item.Classes.Contains("usagePriorityLine") && item.IsEffectivelyVisible)).IsFalse();
                await Assert.That(panel.GetVisualDescendants().OfType<Border>().Any(item => item.Classes.Contains("preferred"))).IsFalse();
                await Assert.That(fixture.Preference.AllowCreditsOverage).IsFalse();

                var normal = model.RuntimeUsageIndicatorGroups.Single();
                var gemini = normal.Rings[0] with { Runtime = RuntimeKind.Gemini, IsPreferred = true, };
                model.RuntimeUsageIndicatorGroups = [normal, new([gemini, gemini with { Pool = RuntimeQuotaPool.ClaudeAndGpt, },]),];
                Dispatcher.UIThread.RunJobs();
                shell.UpdateLayout();
                var groups = usage.GetVisualDescendants().OfType<Border>().Where(item => item.Classes.Contains("usageGroup")).ToArray();
                await Assert.That(groups.Length).IsEqualTo(2);
                await Assert.That(groups[0].Classes.Contains("preferred")).IsFalse();
                await Assert.That(groups[1].Bounds.Width).IsEqualTo(51);
                var marks = groups[1].GetVisualDescendants().OfType<DevAgents.Desktop.Controls.RuntimeBrandLogo>().ToArray();
                await Assert.That(marks.Length).IsEqualTo(2);
                await Assert.That(marks[0].FindControl<Control>("GeminiMark")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(marks[1].FindControl<Control>("ClaudeMark")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(marks[1].FindControl<Control>("GeminiMark")!.IsVisible).IsFalse();
                var groupLine = groups[1].GetVisualDescendants().OfType<Border>()
                    .Single(item => item.Classes.Contains("usagePriorityLine"));
                await Assert.That(groupLine.IsEffectivelyVisible).IsTrue();
                await Assert.That(groupLine.Bounds.Width).IsEqualTo(23);
                await Assert.That(groupLine.TranslatePoint(lineBottom, footer)!.Value.Y).IsEqualTo(footer.Bounds.Height);
                var groupedRings = groups[1].GetVisualDescendants().OfType<DevAgents.Desktop.Controls.UsageRing>().ToArray();
                await Assert.That(groupedRings.Length).IsEqualTo(2);
                var left = groupedRings[0].TranslatePoint(default, footer)!.Value.X;
                var right = groupedRings[1].TranslatePoint(default, footer)!.Value.X + groupedRings[1].Bounds.Width;
                var first = groups[0].TranslatePoint(default, footer)!.Value;
                await Assert.That(groups[1].TranslatePoint(default, footer)!.Value.X - first.X - groups[0].Bounds.Width).IsEqualTo(6);
                await Assert.That(footer.Bounds.Width - right).IsEqualTo(20);
                var markerCenter = groupLine.TranslatePoint(new Point(groupLine.Bounds.Width / 2, 0), footer)!.Value.X;
                await Assert.That(markerCenter).IsEqualTo((left + right) / 2);
                foreach (var groupedRing in groupedRings)
                {
                    await Assert.That(groupedRing.Bounds.Size).IsEqualTo(new Size(20, 20));
                    var ringCenter = groupedRing.TranslatePoint(new Point(0, groupedRing.Bounds.Height / 2), footer)!.Value.Y;
                    await Assert.That(ringCenter).IsEqualTo(center);
                    var bottom = groupedRing.TranslatePoint(new Point(0, groupedRing.Bounds.Height), usage)!.Value;
                    await Assert.That(groupLine.TranslatePoint(default, usage)!.Value.Y).IsGreaterThan(bottom.Y);
                }
            }
            finally
            {
                popup.Hide();
                shell.Close();
                await closed.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>The usage card and the status bar highlight the same temporary preference.</summary>
    [Test]
    public async Task TemporaryPreferenceHighlightsTheSameAccountInUsageBarAndCardsAsync()
    {
        var codex = RuntimeFixture.Available() with { ProfileId = Guid.NewGuid(), };
        var id = Guid.NewGuid();
        var gemini = codex with { Runtime = RuntimeKind.Gemini, ProfileId = id, };
        var now = RuntimeFixture.ObservedAt;
        var window = new PreferredUsageWindow(id, "Gemini", "Daily", now.AddHours(1));
        var preference = new RuntimePreference(Priority: new(RuntimeKind.Codex, window));
        var indicators = RuntimeUsagePresenter.BuildStatusIndicators([codex, gemini,], preference: preference);
        var cards = RuntimeUsagePresenter.BuildPopupSections([codex, gemini,], now, preference: preference);
        await Assert.That(indicators.Single(item => item.IsPreferred).ProfileId).IsEqualTo(id);
        await Assert.That(cards.Single(item => item.IsHighlighted).ProfileId).IsEqualTo(id);
        await Assert.That(cards.Single(item => item.IsPreferred).Runtime).IsEqualTo(RuntimeKind.Codex);
    }

    [Test]
    public async Task GeminiAssignmentIconsShareOnePreferredProviderAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var codex = RuntimeFixture.Available() with { ProfileId = Guid.NewGuid(), };
            var gemini = codex with
            {
                Runtime = RuntimeKind.Gemini,
                ProfileId = Guid.NewGuid(),
                Models =
                [
                    new("gemini-pro", "Gemini Pro", [], null, true),
                    new("claude-opus", "Claude Opus", ["low", "high",], "low", false),
                    new("gpt-test", "GPT", [], null, false),
                ],
                Usage = codex.Usage with
                {
                    Windows =
                    [
                        new("Gemini Models", "5h", 100, 300, null),
                        new("Claude and GPT models", "5h", 50, 300, null),
                    ],
                },
            };
            var vm = new AgentRoleAssignmentViewModel(AgentRole.Prepare, () => { });
            vm.Load([codex, gemini,], null, null, false, true);
            await Assert.That(vm.Providers.Count).IsEqualTo(3);
            var native = vm.Providers[1];
            var partner = vm.Providers[2];
            await Assert.That(native.ModelOptions.Single().ModelId).IsEqualTo("gemini-pro");
            await Assert.That(partner.Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(partner.Pool).IsEqualTo(RuntimeQuotaPool.ClaudeAndGpt);
            await Assert.That(partner.Tooltip).Contains("Gemini · Claude / GPT");
            await Assert.That(partner.ModelOptions.Count).IsEqualTo(2);
            await Assert.That(partner.ModelOptions[1].ModelId).IsEqualTo("gpt-test");
            var editor = new AgentRoleAssignmentEditor() { DataContext = vm, };
            var host = new Window() { Content = editor, Width = 320, Height = 280, };
            host.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var buttons = editor.GetVisualDescendants().OfType<Button>().Where(item => item.Classes.Contains("provider")).ToArray();
                await Assert.That(buttons.Length).IsEqualTo(3);
                var logos = buttons[2].GetVisualDescendants().OfType<DevAgents.Desktop.Controls.RuntimeBrandLogo>()
                    .Where(item => item.IsEffectivelyVisible).ToArray();
                await Assert.That(logos.Length).IsEqualTo(2);
                var hosted = logos.Single(item => item.Runtime == RuntimeKind.ClaudeCode);
                var badge = logos.Single(item => item.Runtime == RuntimeKind.Gemini);
                await Assert.That(hosted.FindControl<Control>("ClaudeMark")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(badge.FindControl<Control>("GeminiMark")!.IsEffectivelyVisible).IsTrue();
                await Assert.That(badge.Bounds.Width).IsLessThan(hosted.Bounds.Width);
                await Assert.That(badge.IsHitTestVisible).IsFalse();
                var standalone = new DevAgents.Desktop.Controls.RuntimeBrandLogo() { Runtime = RuntimeKind.ClaudeCode, };
                await Assert.That(standalone.FindControl<Control>("ClaudeMark")!.IsVisible).IsTrue();
                await Assert.That(hosted.EffectiveBrush).IsEqualTo(standalone.EffectiveBrush);
                native.SelectedModel = native.ModelOptions.Single();
                partner.SelectedModel = partner.ModelOptions[0];
                partner.SelectedEffort = partner.EffortOptions[1];
                await Assert.That(native.HasStatusWarning).IsTrue();
                await Assert.That(partner.HasStatusWarning).IsFalse();
                vm.MoveProvider(partner, 0);
                var saved = vm.OverrideForSave!;
                await Assert.That(saved.ProfileId).IsEqualTo(gemini.ProfileId);
                await Assert.That(saved.Runtime).IsEqualTo(RuntimeKind.Gemini);
                await Assert.That(saved.ModelId).IsEqualTo("claude-opus");
                await Assert.That(saved.ReasoningEffort).IsEqualTo("high");
                await Assert.That(saved.Fallbacks![0].Runtime).IsEqualTo(RuntimeKind.Codex);
                await Assert.That(saved.Fallbacks[1].ModelId).IsEqualTo("gemini-pro");
                vm.Load([codex, gemini,], saved, null, false, true);
                await Assert.That(vm.Providers[0].SelectedEffort?.Effort).IsEqualTo("high");
                vm.Providers[0].ClearCommand.Execute(null);
                await Assert.That(vm.ToOverride()?.Fallbacks?.Single().ModelId).IsEqualTo("gemini-pro");
                var sections = RuntimeUsagePresenter.BuildPopupSections([codex, gemini,], RuntimeFixture.ObservedAt,
                    preference: new(Priority: new(RuntimeKind.Gemini)));
                await Assert.That(sections.Count).IsEqualTo(2);
                await Assert.That(sections[1].IsPreferred).IsTrue();
                await Assert.That(sections[1].Groups.Count).IsEqualTo(2);
            }
            finally
            {
                host.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    public async Task RoleEditorShowsOneFieldPerProviderAndRequiresOneModelAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var codex = RuntimeFixture.Available();
            var geminiId = new Guid("44444444-4444-4444-4444-444444444444");
            var gemini = new RuntimeSnapshot(
                RuntimeKind.Gemini,
                RuntimeConnection.Connected,
                "gemini-account",
                "pro",
                ObservationState.Current,
                RuntimeFixture.ObservedAt,
                [new RuntimeModel("gemini-2.5-pro", "Gemini 2.5 Pro", ["low", "high",], "high", true),],
                new RuntimeUsage(ObservationState.Current, RuntimeFixture.ObservedAt, [], true, true, RuntimeFixture.ObservedAt),
                null,
                geminiId,
                "gem@example.com",
                true);

            var changes = 0;
            var vm = new AgentRoleAssignmentViewModel(AgentRole.Developer, () => changes++);
            var another = gemini with { ProfileId = Guid.NewGuid(), AccountName = "second", };
            var third = codex with { Runtime = RuntimeKind.ClaudeCode, ProfileId = Guid.NewGuid(), };
            vm.Load([codex, gemini, another, third,], null, null, canInherit: false, isControlEnabled: true);

            await Assert.That(vm.OverrideForSave).IsNull();
            await Assert.That(vm.Providers.Count).IsEqualTo(3);
            var first = vm.Providers[0];
            var second = vm.Providers[1];
            await Assert.That(first.CanClear).IsFalse();
            await Assert.That(second.SelectedModel).IsNull();
            await Assert.That(second.ModelOptions.Count).IsEqualTo(2);
            await Assert.That(second.ModelOptions[1].Profile.Label).Contains("second");
            await Assert.That(vm.ToOverride()?.Fallbacks).IsNull();
            first.ClearCommand.Execute(null);
            await Assert.That(changes).IsEqualTo(0);

            var editor = new AgentRoleAssignmentEditor() { DataContext = vm, };
            var host = new Window() { Content = editor, Width = 320, Height = 280, };
            host.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                var buttons = editor.GetVisualDescendants().OfType<Button>().Where(item => item.Classes.Contains("provider")).ToArray();
                await Assert.That(buttons.Length).IsEqualTo(3);
                await Assert.That(editor.GetVisualDescendants().OfType<ComboBox>().Any()).IsFalse();
                await Assert.That(editor.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible)).IsFalse();
                var popup = (DevAgents.Desktop.Controls.WorkspaceFlyout)buttons[1].Flyout!;
                await Assert.That(popup.Content).IsNull();
                popup.ShowAt(buttons[1]);
                Dispatcher.UIThread.RunJobs();
                var content = (Control)popup.Content!;
                var field = content.GetVisualDescendants().OfType<ComboBox>().Single(item => item.Name == "ProviderModel");
                await Assert.That(field.SelectedIndex).IsEqualTo(-1);
                await Assert.That(field.Bounds.Height).IsEqualTo(32);
                field.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(field.Bounds.Height).IsEqualTo(32);
                await Assert.That(content.GetVisualDescendants().OfType<ComboBox>()
                    .Where(box => box.IsEffectivelyVisible).All(box => box.Bounds.Height == 32)).IsTrue();
                await Assert.That(first.CanClear).IsTrue();
                var clear = content.GetVisualDescendants().OfType<Button>().Single(item => item.Command == second.ClearCommand);
                await Assert.That(clear.IsEffectivelyVisible).IsTrue();
                await Assert.That(clear.Parent == field.Parent).IsTrue();
                var saved = vm.ToOverride();
                await Assert.That(saved?.Fallbacks?.Single().ProfileId).IsEqualTo(another.ProfileId);
                await Assert.That(saved?.Fallbacks?.Single().ReasoningEffort).IsEqualTo("high");
                await Assert.That(changes).IsEqualTo(1);
                popup.Hide();
                Dispatcher.UIThread.RunJobs();
                popup.ShowAt(buttons[1]);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(popup.Content).IsSameReferenceAs(content);
                await Assert.That(field.SelectedIndex).IsEqualTo(1);
                popup.Hide();
                Dispatcher.UIThread.RunJobs();
                host.UpdateLayout();
                var start = buttons[1].TranslatePoint(new Point(20, 20), host)!.Value;
                var end = buttons[0].TranslatePoint(new Point(20, 20), host)!.Value;
                host.MouseMove(start);
                host.MouseDown(start, MouseButton.Left);
                host.MouseMove(end, RawInputModifiers.LeftMouseButton);
                host.MouseUp(end, MouseButton.Left);
                host.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(popup.IsOpen).IsFalse();
                await Assert.That(vm.OverrideForSave?.ProfileId).IsEqualTo(another.ProfileId);
                await Assert.That(vm.OverrideForSave?.Fallbacks?.Single().Runtime).IsEqualTo(RuntimeKind.Codex);
                first.ClearCommand.Execute(null);
                await Assert.That(first.SelectedModel).IsNull();
                await Assert.That(second.CanClear).IsFalse();
                second.ClearCommand.Execute(null);
                await Assert.That(changes).IsEqualTo(3);
                await Assert.That(vm.OverrideForSave?.ProfileId).IsEqualTo(another.ProfileId);
                await Assert.That(vm.ToOverride()?.Runtime).IsEqualTo(RuntimeKind.Gemini);
                await Assert.That(vm.ToOverride()?.Fallbacks).IsNull();
            }
            finally
            {
                host.Close();
            }

            var parent = vm.ToOverride();
            vm.Load([codex, gemini, another,], null, parent, true, true);
            await Assert.That(vm.ToOverride()).IsNull();
            await Assert.That(vm.Providers[1].SelectedModel).IsNull();
            await Assert.That(vm.Providers[0].Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(vm.Providers[0].CanEdit).IsFalse();
            vm.IsInherited = false;
            await Assert.That(vm.ToOverride()?.ProfileId).IsEqualTo(another.ProfileId);
            vm.Providers[1].SelectedModel = vm.Providers[1].ModelOptions[0];
            await Assert.That(vm.ToOverride()?.Fallbacks?.Single().Runtime).IsEqualTo(RuntimeKind.Codex);
            vm.IsInherited = true;
            await Assert.That(vm.Providers[1].SelectedModel).IsNull();
            await Assert.That(vm.ToOverride()).IsNull();

            vm.Load([codex with { Models = [], },], null, null, false, true);
            await Assert.That(vm.NeedsModel).IsTrue();
            await Assert.That(vm.OverrideForSave).IsNull();
            await Assert.That(vm.ToOverride()).IsNull();

            var priority = new ProviderPriority(RuntimeKind.Gemini);
            var fixture = new RuntimeFixture() { Preference = new(Priority: priority), };
            using var runtime = fixture.CreateService();
            var role = new AgentRoleAssignment(AgentRole.Developer, Runtime: RuntimeKind.Codex, ModelId: "model-a",
                ReasoningEffort: "low", Fallbacks:
                [
                    new(geminiId, RuntimeKind.Gemini, "gemini-2.5-pro", "high"),
                    new(Runtime: RuntimeKind.Codex, ModelId: "model-a", ReasoningEffort: "high"),
                ]);
            vm.Load([codex, gemini,], role, null, false, true, runtime: runtime);
            await Assert.That(vm.Providers.Count).IsEqualTo(2);
            await Assert.That(vm.ToOverride()?.Runtime).IsEqualTo(RuntimeKind.Codex);
            await Assert.That(vm.ToOverride()?.Fallbacks?.Count).IsEqualTo(2);
            vm.MoveProvider(vm.Providers[1], 0);
            await Assert.That(vm.ToOverride()?.Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(vm.ToOverride()?.Fallbacks?.Count).IsEqualTo(2);
            vm.MoveProvider(vm.Providers[1], 0);
            vm.Providers[1].SelectedEffort = vm.Providers[1].EffortOptions[0];
            await Assert.That(vm.ToOverride()?.Fallbacks?.Count).IsEqualTo(2);
            vm.Providers[0].ClearCommand.Execute(null);
            await Assert.That(vm.ToOverride()?.Fallbacks).IsNull();
            await Assert.That(vm.ToOverride()?.Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(vm.ToOverride()?.ReasoningEffort).IsEqualTo("low");

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    [Test]
    [Arguments("gemini-4-neon", "Gemini 4 Neon", "Neon")]
    [Arguments("gemini-neon-high", "Gemini Neon (High)", "Neon")]
    [Arguments("gemini-4-carbon", "Gemini 4 Carbon", "Carbon")]
    [Arguments("gemini-2.5-pro", "Gemini 2.5 Pro", "2.5 Pro")]
    [Arguments("gemini-2.5-flash-lite", "Gemini 2.5 Flash-Lite", "2.5 Lite")]
    [Arguments("astra-6", "Astra 6", "Astra 6")]
    [Arguments("gpt-5.4", "GPT-5.4", "GPT 5.4")]
    [Arguments("gpt-5.4-mini", "gpt-5.4-mini", "5.4 Mini")]
    [Arguments("gpt-5.3-codex", "gpt-5.3-codex", "5.3 Codex")]
    [Arguments("gpt-5.3-codex-spark", "gpt-5.3-codex-spark", "5.3 Spark")]
    [Arguments("claude-sonnet-4-5-20250929", "Claude Sonnet 4.5", "Sonnet 4.5")]
    public async Task ShortModelNameFormatterProducesCompactLabelsAsync(
        string modelId, string displayName, string expected)
    {
        await Assert.That(AgentModelShortNameFormatter.Format(modelId, displayName)).IsEqualTo(expected);
    }

    [Test]
    public async Task ExternalAcpProfilePresetAcknowledgmentEditAndRemoveWorkAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var acpAdapter = new FakeDesktopAcpRuntime();
            var fixture = new RuntimeFixture();
            using var runtime = fixture.CreateService(extraRuntimes: acpAdapter);
            using var appearance = new AppearanceFixture().CreateService();
            using var workspaceFixture = new WorkspaceFixture();
            var model = new WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                workspaceFixture.Service,
                appearance);
            var settings = new RuntimeSettingsView() { DataContext = model, };
            var window = new Window() { Content = settings, };
            window.Show();
            try
            {
                await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
                settings.SelectAi();
                Dispatcher.UIThread.RunJobs();

                model.ChooseConnectProviderCommand.Execute(RuntimeKind.Acp);
                await Assert.That(model.IsConnectAcp).IsTrue();

                model.ApplyAcpPresetCommand.Execute("custom");
                await Assert.That(model.AcpDisplayName).IsEqualTo("");
                await Assert.That(model.AcpExecutable).IsEqualTo("");

                model.ApplyAcpPresetCommand.Execute("pi");
                await Assert.That(model.AcpDisplayName).IsEqualTo("Pi");
                await Assert.That(model.AcpExecutable).IsEqualTo("pi-acp");
                await Assert.That(model.CanSaveAcpProfile).IsFalse();

                model.AcpUserManagedAcknowledged = true;
                await Assert.That(model.CanSaveAcpProfile).IsTrue();

                await model.SaveAcpProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var acpItem = model.ConnectedAiItems.Single(item => item.Runtime == RuntimeKind.Acp);
                await Assert.That(acpItem.DisplayName).IsEqualTo("Pi");
                await Assert.That(acpItem.IsUserManaged).IsTrue();
                await Assert.That(acpItem.ShowCreditsOverage).IsFalse();
                await Assert.That(acpItem.CanEdit).IsTrue();
                await Assert.That(acpItem.IsConnected).IsTrue();

                // Verify status indicator and popup section render UserManaged ACP cleanly without quota warnings.
                var acpIndicator = model.RuntimeUsageIndicators.Single(item => item.ProfileId == acpItem.ProfileId);
                await Assert.That(acpIndicator.State).IsEqualTo(UsageIndicatorState.Normal);
                await Assert.That(acpIndicator.Tooltip!).Contains("User-managed");
                var acpSection = model.UsagePopupSections.Single(section => section.Runtime == RuntimeKind.Acp);
                await Assert.That(acpSection.IndicatorState).IsEqualTo(UsageIndicatorState.Normal);
                await Assert.That(acpSection.EmptyMessage).IsEqualTo("Quota managed externally.");

                // Edit the ACP profile.
                model.BeginEditAcpProfileCommand.Execute(acpItem.ProfileId);
                await Assert.That(model.EditingAcpProfileId).IsEqualTo(acpItem.ProfileId);
                model.AcpDisplayName = "Pi Updated";
                model.AcpArguments = "--stdio";
                await model.SaveAcpProfileCommand.ExecuteAsync(null).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();

                var editedItem = model.ConnectedAiItems.Single(item => item.Runtime == RuntimeKind.Acp);
                await Assert.That(editedItem.ProfileId).IsEqualTo(acpItem.ProfileId);
                await Assert.That(editedItem.DisplayName).IsEqualTo("Pi Updated");

                // Remove the ACP profile; no phantom default ACP profile should appear.
                await model.RemoveAiProfileAsync(editedItem.ProfileId).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.ConnectedAiItems.Any(item => item.Runtime == RuntimeKind.Acp)).IsFalse();
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private sealed class FakeDesktopAcpRuntime : IAgentRuntime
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
            return Task.FromResult(new RuntimeSnapshot(
                RuntimeKind.Acp,
                RuntimeConnection.Connected,
                $"acp:{profile.Id:N}",
                profile.Executable ?? "pi-acp",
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