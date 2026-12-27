// -----------------------------------------------------------------------
// <copyright file="DesktopRuntimeSettingsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Runtimes;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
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
            var changeCount = 0;
            var vm = new AgentRoleAssignmentViewModel(AgentRole.Chat, () => changeCount++);

            vm.Load([available,], savedAssignment, null, canInherit: false, isControlEnabled: true);

            await Assert.That(changeCount).IsEqualTo(0);
            await Assert.That(vm.HasUnavailableSelection).IsTrue();
            await Assert.That(vm.UnavailableSelectionDiagnostic).IsNotNull();
            await Assert.That(vm.Candidates[0].HasStatusWarning).IsTrue();
            await Assert.That(vm.Candidates[0].StatusWarningText).IsNotNull();
            await Assert.That(vm.Candidates[0].ShowExhaustedBadgeOnly).IsFalse();
            await Assert.That(vm.ModelOptions.Last().IsUnavailable).IsTrue();
            await Assert.That(vm.ModelOptions.Last().Label).Contains("removed-model");
            await Assert.That(vm.EffortOptions.Last().IsUnavailable).IsTrue();
            await Assert.That(vm.EffortOptions.Last().Label).Contains("xhigh");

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

    [Test]
    public async Task RoleAssignmentSupportsCompactFallbackAddReorderAndRemoveAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var codex = RuntimeFixture.Available();
            var geminiId = new Guid("44444444-4444-4444-4444-444444444444");
            var gemini = new RuntimeSnapshot(
                RuntimeKind.Gemini,
                RuntimeConnection.Connected,
                true,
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

            var vm = new AgentRoleAssignmentViewModel(AgentRole.Developer, () => { });
            vm.Load([codex, gemini,], null, null, canInherit: false, isControlEnabled: true);

            await Assert.That(vm.Candidates.Count).IsEqualTo(1);
            await Assert.That(vm.CanRemoveCandidate).IsFalse();
            await Assert.That(vm.CanAddCandidate).IsTrue();

            var added = vm.AddFallbackCandidate();
            await Assert.That(added).IsNotNull();
            await Assert.That(vm.Candidates.Count).IsEqualTo(2);
            await Assert.That(vm.Candidates[1].Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(vm.Candidates[1].ShowSeparatorBefore).IsTrue();
            await Assert.That(vm.Candidates[0].ProfileDisplayLabel).DoesNotContain("#1");
            await Assert.That(vm.Candidates[1].ProfileDisplayLabel).DoesNotContain("#2");
            await Assert.That(vm.Candidates[0].InteractionHintText).DoesNotContain("#1");

            await Assert.That(vm.MoveCandidate(0, 1)).IsTrue();
            await Assert.That(vm.Candidates[0].Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(vm.Candidates[1].Runtime).IsEqualTo(RuntimeKind.Codex);

            var saved = vm.ToOverride();
            await Assert.That(saved).IsNotNull();
            await Assert.That(saved!.Runtime).IsEqualTo(RuntimeKind.Gemini);
            await Assert.That(saved.Fallbacks).IsNotNull();
            await Assert.That(saved.Fallbacks!.Count).IsEqualTo(1);
            await Assert.That(saved.Fallbacks[0].Runtime).IsEqualTo(RuntimeKind.Codex);

            await Assert.That(vm.RemoveCandidate(vm.Candidates[1])).IsTrue();
            await Assert.That(vm.Candidates.Count).IsEqualTo(1);
            await Assert.That(vm.RemoveCandidate(vm.Candidates[0])).IsFalse();
            await Assert.That(vm.Candidates[0].ShortModelLabel).IsEqualTo("2.5 Pro");
            await Assert.That(vm.Candidates[0].FullModelLabel).IsEqualTo("Gemini 2.5 Pro");
            await Assert.That(vm.Candidates[0].ProfileDisplayLabel).Contains("Gemini");
            await Assert.That(vm.Candidates[0].EffortDisplayLabel).IsEqualTo("high");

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
            var tools = new EngineeringToolsService(new InstalledPassenger());
            using var workspaceFixture = new WorkspaceFixture();
            var model = new WorkspaceViewModel(
                new DesktopChatFixture(),
                runtime,
                tools,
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
                false,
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
                false,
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

    private sealed class InstalledPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}