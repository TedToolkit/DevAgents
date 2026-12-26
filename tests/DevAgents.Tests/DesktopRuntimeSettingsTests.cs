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

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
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
            var tools = new EngineeringToolsService(new InstalledPassenger());
            using var workspaceFixture = new WorkspaceFixture();
            var workspace = workspaceFixture.Service;
            var model = new WorkspaceViewModel(new DesktopChatFixture(),
                runtime, tools, workspace, appearance);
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
                settings.SelectAi();
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.AccountStatus).IsEqualTo("Connected · test");
                await Assert.That(model.CanRefreshRuntime).IsTrue();
                await Assert.That(model.ApplicationChatAgentRole.ModelOptions.Count).IsEqualTo(1);
                await Assert.That(model.ApplicationChatAgentRole.ModelOptions[0].ModelId).IsEqualTo("model-a");
                var roleEditor = settings.GetVisualDescendants().OfType<AgentRoleAssignmentEditor>().Single();
                await Assert.That(roleEditor.DataContext).IsEqualTo(model.ApplicationChatAgentRole);
                var creditsToggle = settings.FindControl<ToggleSwitch>("AllowCreditsOverageSwitch");
                await Assert.That(creditsToggle).IsNotNull();
                await Assert.That(model.AllowCreditsOverage).IsFalse();
                creditsToggle!.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                await Assert.That(runtime.State.Preference.AllowCreditsOverage).IsTrue();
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
            var vm = new AgentRoleAssignmentViewModel(AgentRole.Chat, () => { });

            vm.Load([available,], savedAssignment, null, canInherit: false, isControlEnabled: true);

            await Assert.That(vm.HasUnavailableSelection).IsTrue();
            await Assert.That(vm.UnavailableSelectionDiagnostic).IsNotNull();
            await Assert.That(vm.ModelOptions.Last().IsUnavailable).IsTrue();
            await Assert.That(vm.ModelOptions.Last().Label).Contains("removed-model");
            await Assert.That(vm.EffortOptions.Last().IsUnavailable).IsTrue();
            await Assert.That(vm.EffortOptions.Last().Label).Contains("xhigh");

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
            await Assert.That(vm.HasUnavailableSelection).IsFalse();
            await Assert.That(vm.UnavailableSelectionDiagnostic).IsNull();

            var missingProfile = new AgentRoleAssignment(AgentRole.Prepare, Guid.NewGuid(), RuntimeKind.Gemini, "gemini-2.5-pro");
            vm.Load([available,], missingProfile, null, canInherit: false, isControlEnabled: true);
            await Assert.That(vm.HasUnavailableSelection).IsTrue();
            await Assert.That(vm.ProfileOptions.Last().IsUnavailable).IsTrue();
            var preservedMissingProfile = vm.ToOverride();
            await Assert.That(preservedMissingProfile?.ProfileId).IsEqualTo(missingProfile.ProfileId);
            await Assert.That(preservedMissingProfile?.ModelId).IsEqualTo("gemini-2.5-pro");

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