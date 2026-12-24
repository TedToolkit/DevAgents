// -----------------------------------------------------------------------
// <copyright file="DesktopUpdateTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.EngineeringTools;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests.Updates;

internal sealed class DesktopUpdateTests
{
    [Test]
    public async Task StatusBarPlacesUpdateIndicatorToLeftOfUsageButtonAndReflectsStagesAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var updates = new StubUpdateService(CreateState(ApplicationUpdateStage.Idle));
            using var runtime = new RuntimeFixture().CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            using var workspace = new WorkspaceFixture();
            var model = new WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                new EngineeringToolsService(new StubToolLocator()),
                workspace.Service,
                appearance,
                updates: updates);

            var window = new MainWindow() { DataContext = model, };
            var updateButton = window.FindControl<Button>("UpdateStatusButton")!;
            var usageButton = window.FindControl<Button>("RuntimeUsageButton")!;
            await Assert.That(updateButton).IsNotNull();
            await Assert.That(usageButton).IsNotNull();
            await Assert.That(ReferenceEquals(updateButton.Parent, usageButton.Parent)).IsTrue();
            await Assert.That(Grid.GetColumn(updateButton)).IsLessThan(Grid.GetColumn(usageButton));
            await Assert.That(ToolTip.GetTip(updateButton)).IsNull();
            await Assert.That(updateButton.IsVisible).IsFalse();

            using var monitorCts = new CancellationTokenSource();
            var monitorTask = model.MonitorAsync(monitorCts.Token);
            await Task.Delay(30).ConfigureAwait(true);

            updates.Publish(CreateState(ApplicationUpdateStage.Available, 0));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(model.ShowUpdateIndicator).IsTrue();
            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(updates.DownloadRequests).IsEqualTo(1);

            updates.Publish(CreateState(ApplicationUpdateStage.Downloading, 42));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(model.ShowUpdateIndicator).IsTrue();
            await Assert.That(model.UpdateIndicatorText).Contains("42%");
            await Assert.That(updateButton.IsVisible).IsTrue();

            updates.Publish(CreateState(ApplicationUpdateStage.Ready, 100));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(model.UpdateIndicatorText).Contains("2026.12.24.1");

            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(updates.RestartRequests).IsEqualTo(1);

            updates.Publish(CreateState(ApplicationUpdateStage.Failed, 0));
            await Task.Delay(30).ConfigureAwait(true);
            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(updates.DownloadRequests).IsEqualTo(2);

            Uri? openedUri = null;
            model.ExternalUpdateUriRequested += (_, uri) => openedUri = uri;
            updates.Publish(CreateState(ApplicationUpdateStage.Available, 0, canSelfUpdate: false));
            await Task.Delay(30).ConfigureAwait(true);
            updateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(30).ConfigureAwait(true);
            await Assert.That(openedUri).IsNotNull();

            var settings = new RuntimeSettingsView() { DataContext = model, };
            var settingsWindow = new Window() { Width = 860, Height = 640, Content = settings, };
            settingsWindow.Show();
            try
            {
                settings.SelectGeneral();
                Dispatcher.UIThread.RunJobs();
                settingsWindow.UpdateLayout();
                await Assert.That(settings.FindControl<TextBlock>("CurrentVersionText")!.Text).IsEqualTo("2026.12.23.0");
                await Assert.That(settings.FindControl<TextBlock>("AvailableVersionText")!.Text).IsEqualTo("2026.12.24.1");
                var releaseNotesExpander = settings.FindControl<Expander>("ReleaseNotesExpander")!;
                await Assert.That(releaseNotesExpander.IsExpanded).IsFalse();
                releaseNotesExpander.IsExpanded = true;
                Dispatcher.UIThread.RunJobs();
                settingsWindow.UpdateLayout();
                var releaseMarkdown = settings.FindControl<MarkdownDocumentView>("ReleaseNotesMarkdown")!;
                await Assert.That(releaseMarkdown.Markdown).Contains("Release highlights");
                await Assert.That(releaseMarkdown.Bounds.Height).IsGreaterThan(0);
            }
            finally
            {
                settingsWindow.Close();
            }

            await monitorCts.CancelAsync().ConfigureAwait(true);
            await monitorTask.ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static ApplicationUpdateState CreateState(
        ApplicationUpdateStage stage,
        int percent = 0,
        bool canSelfUpdate = true)
    {
        var release = stage == ApplicationUpdateStage.Idle
            ? null
            : new AvailableReleaseInfo(
                "2026.12.24.1",
                "2026.12.24.1",
                new("https://github.com/TedToolkit/DevAgents/releases/tag/2026.12.24.1"),
                new("https://github.com/TedToolkit/DevAgents/releases/download/2026.12.24.1/DevAgents-windows-x64.exe"),
                "DevAgents-windows-x64.exe",
                "Release highlights",
                null,
                false);
        return new(
            "2026.12.23.0",
            canSelfUpdate,
            "C:\\Apps\\DevAgents",
            canSelfUpdate ? null : "Non-installed build",
            new("https://github.com/TedToolkit/DevAgents/releases"),
            new(),
            stage,
            release,
            percent,
            null,
            null,
            null);
    }

    private sealed class StubUpdateService(ApplicationUpdateState initial) : IApplicationUpdateService
    {
        private ApplicationUpdateState _state = initial;

        public event EventHandler<ApplicationUpdateStateChangedEventArgs>? Changed;

        public event EventHandler? RestartShutdownRequested;

        public int RestartRequests { get; private set; }

        public int CheckRequests { get; private set; }

        public int DownloadRequests { get; private set; }

        public ApplicationUpdateState State
        {
            get
            {
                return _state;
            }
        }

        public void Publish(ApplicationUpdateState next)
        {
            _state = next;
            Changed?.Invoke(this, new(next));
        }

        public Task<ApplicationUpdateState> CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
        {
            CheckRequests++;
            return Task.FromResult(_state);
        }

        public Task<ApplicationUpdateState> DownloadAvailableUpdateAsync(CancellationToken cancellationToken)
        {
            DownloadRequests++;
            return Task.FromResult(_state);
        }

        public Task<ApplicationUpdateActionResult> RequestRestartToUpdateAsync(CancellationToken cancellationToken)
        {
            RestartRequests++;
            RestartShutdownRequested?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(new ApplicationUpdateActionResult(true, true, "Restarting"));
        }

        public Task<ApplicationUpdateState> SetPreferenceAsync(
            ApplicationUpdatePreference preference, CancellationToken cancellationToken)
        {
            _state = _state with { Preference = preference, };
            return Task.FromResult(_state);
        }

        public Task MonitorAsync(CancellationToken cancellationToken)
        {
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        public void PrepareForWindowClose()
        {
        }

        public void InstallPendingOnExit()
        {
        }
    }

    private sealed class StubToolLocator : IEngineeringToolLocator
    {
        public string? FindPassenger()
        {
            return null;
        }
    }
}