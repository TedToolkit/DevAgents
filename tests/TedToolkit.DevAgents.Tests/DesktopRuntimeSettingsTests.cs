// -----------------------------------------------------------------------
// <copyright file="DesktopRuntimeSettingsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using TedToolkit.DevAgents.Application.Agents;
using TedToolkit.DevAgents.Application.EngineeringTools;
using TedToolkit.DevAgents.Application.Issues;
using TedToolkit.DevAgents.Application.Repositories;
using TedToolkit.DevAgents.Application.Runtimes;
using TedToolkit.DevAgents.Desktop.ViewModels;
using TedToolkit.DevAgents.Desktop.Views;

namespace TedToolkit.DevAgents.Tests;

internal sealed class DesktopRuntimeSettingsTests
{
    [Test]
    public async Task SettingsShowPassengerIndependentlyAndUpdateAfterRuntimeDiscoveryAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var fixture = new RuntimeFixture() { InspectionGate = gate, };
            using var runtime = new RuntimeService(fixture, fixture, new RuntimeTestClock(RuntimeFixture.ObservedAt));
            using var appearance = new AppearanceFixture().CreateService();
            var agents = new AgentWorkflow(fixture, runtime);
            var repository = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new InstalledPassenger());
            using var workspace = new TedToolkit.DevAgents.Application.Workspaces.WorkspaceService(
                new TedToolkit.DevAgents.Infrastructure.Workspaces.WorkspaceManifestStore(),
                new TedToolkit.DevAgents.Infrastructure.Workspaces.HostCredentialStore(),
                new TedToolkit.DevAgents.Infrastructure.Workspaces.GitHubProjectProvider(),
                new TedToolkit.DevAgents.Infrastructure.Workspaces.GitCheckoutInspector(),
                new TedToolkit.DevAgents.Infrastructure.Workspaces.WorkspaceHistoryStore());
            var model = new WorkspaceViewModel(agents, repository, new IssueWorkflow(agents, repository),
                runtime, tools, workspace, appearance);
            var settings = new RuntimeSettingsView() { DataContext = model, };
            var window = new Window() { Content = settings, };
            window.Show();
            using var monitorCancellation = new CancellationTokenSource();
            var monitor = model.MonitorAsync(monitorCancellation.Token);
            try
            {
                var tabs = settings.FindControl<TabControl>("SettingsTabs")!;
                await Assert.That(model.IsCheckingRuntime).IsTrue();
                await Assert.That(model.CanRefreshRuntime).IsFalse();
                await Assert.That(settings.FindControl<TextBlock>("CodexAccountStatus")!.Text).IsEqualTo("Checking Codex...");
                tabs.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(settings.FindControl<TextBlock>("PassengerAvailability")!.Text).IsEqualTo("Available");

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
                tabs.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(settings.FindControl<TextBlock>("CodexAccountStatus")!.Text).IsEqualTo("Connected · test");
                await Assert.That(model.CanRefreshRuntime).IsTrue();
                await Assert.That(model.ModelOptions.Count).IsEqualTo(2);
                await Assert.That(model.PassengerStatus).IsEqualTo("Available");
                await Assert.That(fixture.InspectCalls).IsEqualTo(1);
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

    private sealed class InstalledPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}