// -----------------------------------------------------------------------
// <copyright file="DesktopRuntimeSettingsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Repositories;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

namespace DevAgents.Tests;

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
            using var runtime = fixture.CreateService();
            using var appearance = new AppearanceFixture().CreateService();
            var repository = new RepositoryCatalog([]);
            var tools = new EngineeringToolsService(new InstalledPassenger());
            using var workspaceFixture = new WorkspaceFixture();
            var workspace = workspaceFixture.Service;
            var model = new WorkspaceViewModel(repository, new DesktopChatFixture(),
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
                    .Single(button => Equals(button.Content, "Remove") && button.IsEffectivelyVisible);
                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var confirmation = window.OwnedWindows.OfType<ConfirmationDialog>().Single();
                await Assert.That(confirmation.FindControl<TextBlock>("ConfirmationMessage")!.Text).Contains("Renamed");
                confirmation.FindControl<Button>("CancelConfirmationButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                await Assert.That(workspace.State.Connections.Count).IsEqualTo(1);

                remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                confirmation = window.OwnedWindows.OfType<ConfirmationDialog>().Single();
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

    private sealed class InstalledPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}