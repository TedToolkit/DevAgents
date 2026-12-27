// -----------------------------------------------------------------------
// <copyright file="DesktopTrayAndLifecycleTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Desktop;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Desktop;

using TedToolkit.Localizations;

namespace DevAgents.Tests;

internal sealed class DesktopTrayAndLifecycleTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task CloseToTraySettingTogglesAndPersistsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-tray-setting-{Guid.NewGuid():N}");
        var desktopPath = Path.Combine(root, "desktop.json");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var desktopPref = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();
                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    new EngineeringToolsService(new StubPassenger()),
                    workspace.Service,
                    appearance,
                    desktopPreferences: desktopPref);

                var settings = new RuntimeSettingsView() { DataContext = model, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    settings.SelectGeneral();
                    Dispatcher.UIThread.RunJobs();

                    var toggle = settings.FindControl<ToggleSwitch>("CloseToTraySwitch")!;
                    await Assert.That(toggle.IsChecked == true).IsTrue();
                    await Assert.That(settings.FindControl<TextBlock>("SystemTrayHeading")!.Text).IsEqualTo("System tray");

                    toggle.IsChecked = false;
                    await Task.Delay(50).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.CloseToTray).IsFalse();

                    await model.StopAsync().ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                using var reopened = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                await Assert.That(reopened.State.Preference.CloseToTray).IsFalse();
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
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
    [NotInParallel("DesktopHeadless")]
    public async Task MainWindowHidesToTrayRestoresIdempotentlyAndExitsExplicitlyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-tray-lifecycle-{Guid.NewGuid():N}");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();
                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    new EngineeringToolsService(new StubPassenger()),
                    workspace.Service,
                    appearance);

                var hideToTray = true;
                var mainWindow = new MainWindow()
                {
                    DataContext = model,
                    CanHideToTray = () => hideToTray,
                };
                var lease = new FakeSingleInstanceLease();
                using var tray = new DesktopTrayController(
                    Avalonia.Application.Current,
                    null,
                    mainWindow,
                    model,
                    appearance,
                    lease,
                    allowPlatformTray: false);

                mainWindow.Show();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mainWindow.IsShownAndUnminimized).IsTrue();
                await Assert.That(tray.ToggleVisibilityHeader).IsEqualTo(Localization.Tray.Hide);
                await Assert.That(tray.TooltipText).IsEqualTo(Localization.Tray.TooltipIdle);

                mainWindow.Close();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mainWindow.IsVisible).IsFalse();
                await Assert.That(mainWindow.ShowInTaskbar).IsFalse();
                await Assert.That(tray.ToggleVisibilityHeader).IsEqualTo(Localization.Tray.Open);

                tray.SimulateLeftClick();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mainWindow.IsVisible).IsTrue();
                await Assert.That(mainWindow.ShowInTaskbar).IsTrue();
                await Assert.That(tray.ToggleVisibilityHeader).IsEqualTo(Localization.Tray.Hide);

                tray.InvokeToggleVisibility();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mainWindow.IsVisible).IsFalse();

                lease.RequestActivation();
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(mainWindow.IsVisible).IsTrue();

                model.PendingDecisions =
                [
                    new ChatDecisionItem(
                        new ChatDecision(
                            Guid.NewGuid(),
                            1,
                            new ChatContext(
                                Guid.NewGuid(),
                                new RepositoryIdentity(
                                    RepositoryPlatform.GitHub,
                                    new Uri("https://api.github.com/"),
                                    1)),
                            Enum.GetValues<ChatDecisionKind>()[0],
                            ChatDecisionState.Pending,
                            "Test decision",
                            "Summary"),
                        "Destination"),
                ];
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tray.IsPendingDecisionsVisible).IsTrue();
                await Assert.That(tray.PendingDecisionsHeader).Contains("1");
                await Assert.That(tray.TooltipText).Contains("1");

                model.IsUpdateChecking = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tray.IsUpdateEnabled).IsFalse();
                await Assert.That(tray.UpdateHeader).IsEqualTo(Localization.Tray.CheckingForUpdates);

                model.IsUpdateChecking = false;
                model.AvailableUpdateVersion = "2026.12.24.1";
                model.CanRestartToUpdate = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tray.IsUpdateEnabled).IsTrue();
                await Assert.That(tray.UpdateHeader).Contains("2026.12.24.1");

                await appearance.SetPreferenceAsync(
                    new AppearancePreference(AppearanceLanguage.SimplifiedChinese, AppearanceTheme.System),
                    CancellationToken.None).ConfigureAwait(true);
                await Task.Delay(50).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(tray.ExitHeader).IsEqualTo("退出 DevAgents");
                var trayPresenter = new MenuFlyoutPresenter();
                var exitMenuItem = new MenuItem() { Header = tray.ExitHeader, };
                var otherMenuItem = new MenuItem() { Header = tray.SettingsHeader, };
                trayPresenter.Items.Add(exitMenuItem);
                trayPresenter.Items.Add(otherMenuItem);
                await Assert.That(DesktopTrayController.ApplyExitMenuItemStyle(exitMenuItem)).IsTrue();
                await Assert.That(exitMenuItem.Classes.Contains("danger")).IsTrue();
                await Assert.That(DesktopTrayController.ApplyExitMenuItemStyle(otherMenuItem)).IsFalse();
                await Assert.That(otherMenuItem.Classes.Contains("danger")).IsFalse();

                hideToTray = false;
                var closed = false;
                mainWindow.Closed += (_, _) => closed = true;
                tray.InvokeExit();
                await Task.Delay(100).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(closed).IsTrue();
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private sealed class FakeSingleInstanceLease : ISingleInstanceLease
    {
        public bool IsPrimary
        {
            get
            {
                return true;
            }
        }

        public event EventHandler? ActivationRequested;

        public void RequestActivation()
        {
            ActivationRequested?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
        }
    }

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}