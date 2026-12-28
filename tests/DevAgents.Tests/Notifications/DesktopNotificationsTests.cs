// -----------------------------------------------------------------------
// <copyright file="DesktopNotificationsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Application.Activity;
using DevAgents.Application.Appearance;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Notifications;

namespace DevAgents.Tests;

internal sealed class DesktopNotificationsTests
{
    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task NotificationsTabAppliesPresetsSavesSettingsAndSendsTestEmailAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-desktop-notif-{Guid.NewGuid():N}");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json"))),
                    new AppearanceFixture());
                var runtimeFixture = new RuntimeFixture();
                using var runtime = runtimeFixture.CreateService();
                using var workspaceFixture = new WorkspaceFixture();
                var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
                using var activity = new AgentActivityService(
                    new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(root, "activity.json"))),
                    clock);
                var notifStore = new NotificationSettingsStore(
                    new NotificationSettingsStoreOptions(Path.Combine(root, "notifications.json")));
                var fakeChannel = new StubEmailChannel();
                using var notifications = new NotificationCoordinator(
                    notifStore,
                    new StubCredentialStore(),
                    activity,
                    [fakeChannel,],
                    clock,
                    TimeZoneInfo.Utc);

                var workspace = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    workspaceFixture.Service,
                    appearance,
                    activity: activity,
                    notifications: notifications);
                var model = workspace.Notifications;
                var settings = new RuntimeSettingsView() { DataContext = workspace, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                try
                {
                    settings.SelectNotifications();
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.Email.SecretPlaceholder).DoesNotContain("keep saved");
                    await Assert.That(model.Email.ShowEmptyEmailState).IsTrue();
                    await Assert.That(model.Email.ShowSavedEmailRow).IsFalse();
                    await Assert.That(model.IsEmailEditorOpen).IsFalse();
                    var panel = settings.FindControl<NotificationSettingsView>("NotificationsPanel")!;
                    await Assert.That(panel.FindControl<StackPanel>("EmptyEmailStatePanel")!.IsVisible).IsTrue();

                    // Open the add-email flyout and verify progressive disclosure.
                    await Assert.That(panel.DataContext).IsSameReferenceAs(model);
                    panel.FindControl<Button>("ConnectEmailButton")!.Command!.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsEmailEditorOpen).IsTrue();
                    await Assert.That(model.Email.ShowEmailNextStep).IsFalse();
                    await Assert.That(model.Email.ShowEmailHelpLink).IsFalse();

                    // Typing a QQ address auto-detects QQMail preset, reveals next step + QQ guide link, and keeps advanced collapsed.
                    model.Email.FromAddress = "me@qq.com";
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.Email.ShowEmailNextStep).IsTrue();
                    await Assert.That(model.Email.ShowEmailSecretEditor).IsTrue();
                    await Assert.That(model.Email.ShowSavedEmailSecretChip).IsFalse();
                    await Assert.That(model.Email.ShowEmailHelpLink).IsTrue();
                    await Assert.That(model.Email.ProviderHelpLinkText).Contains("QQ");
                    await Assert.That(model.Email.ProviderPresetIndex).IsEqualTo((int)EmailProviderPreset.QQMail);
                    await Assert.That(model.Email.SmtpHost).IsEqualTo("smtp.qq.com");
                    await Assert.That(model.Email.SmtpPort).IsEqualTo(465);
                    await Assert.That(model.Email.IsEmailAdvancedExpanded).IsFalse();
                    await Assert.That(model.Email.HasEmailProviderHelpUrl).IsTrue();
                    await Assert.That(model.Email.ProviderHelpUrl).IsEqualTo("https://service.mail.qq.com/detail/0/75");
                    await Assert.That(model.Email.DetectionSummary).Contains("smtp.qq.com:465");

                    // Unknown domain automatically switches to CustomSmtp and expands Advanced settings.
                    model.Email.FromAddress = "me@mycompany.org";
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.ShowEmailNextStep).IsTrue();
                    await Assert.That(model.Email.ShowEmailHelpLink).IsFalse();
                    await Assert.That(model.Email.ProviderPresetIndex).IsEqualTo((int)EmailProviderPreset.CustomSmtp);
                    await Assert.That(model.Email.IsEmailAdvancedExpanded).IsTrue();
                    await Assert.That(model.Email.HasEmailProviderHelpUrl).IsFalse();

                    var presetSelector = panel.FindControl<ComboBox>("EmailPresetSelector")!;
                    presetSelector.SelectedIndex = (int)EmailProviderPreset.QQMail;
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.IsEmailAdvancedExpanded).IsFalse();

                    var submitButton = panel.FindControl<Button>("ConnectEmailSubmitButton")!;
                    await Assert.That(submitButton.Classes.Contains("primary")).IsTrue();

                    // Toggling a rule while flyout is open must auto-save without wiping the unsaved email draft.
                    model.Email.FromAddress = "me@qq.com";
                    model.Email.SecretInput = "qq-auth-code";
                    var savedEmail = notifications.State.Settings.EffectiveEmail;
                    var ruleSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    notifications.Changed += (_, _) => ruleSaved.TrySetResult();
                    model.NotifyInformational = true;
                    await ruleSaved.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    var savedRules = notifStore.Read();
                    await Assert.That((savedRules.EnabledCategories & NotificationEventCategory.Informational) != 0).IsTrue();
                    await Assert.That(savedRules.EffectiveEmail).IsEqualTo(savedEmail);
                    await Assert.That(notifications.State.HasStoredCredential).IsFalse();
                    await Assert.That(model.Email.SecretInput).IsEqualTo("qq-auth-code");
                    await Assert.That(model.Email.FromAddress).IsEqualTo("me@qq.com");

                    // Connect persists the account, auto-closes the flyout, and shows no "saved" banner.
                    await model.ConnectEmailAccountCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.IsEmailEditorOpen).IsFalse();
                    await Assert.That(model.NotificationStatus).IsNull();
                    await Assert.That(notifications.State.Settings.Enabled).IsTrue();
                    await Assert.That(notifications.State.Settings.EffectiveEmail.Enabled).IsTrue();
                    await Assert.That(notifications.State.Settings.EffectiveEmail.FromAddress).IsEqualTo("me@qq.com");
                    await Assert.That(notifications.State.HasStoredCredential).IsTrue();
                    await Assert.That(model.Email.ShowSavedEmailRow).IsTrue();
                    await Assert.That(model.Email.ShowEmptyEmailState).IsFalse();
                    await Assert.That(model.Email.SavedEmailAddressDisplay).IsEqualTo("me@qq.com");
                    await Assert.That(model.Email.IsEmailAccountConnected).IsTrue();

                    // Sending a test email from the connected row reports status without altering settings.
                    await model.SendTestEmailCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(fakeChannel.SentCount).IsEqualTo(1);
                    await Assert.That(model.NotificationError).IsNull();
                    await Assert.That(model.NotificationStatus).IsNotNull();

                    // Edit mode displays the read-only vault pill instead of an empty password box.
                    model.OpenEmailEditorCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsEmailEditorOpen).IsTrue();
                    await Assert.That(model.Email.ShowSavedEmailSecretChip).IsTrue();
                    await Assert.That(model.Email.ShowEmailSecretEditor).IsFalse();
                    await Assert.That(model.Email.ShowEmailHelpLink).IsFalse();

                    // Clicking Change reveals the password editor + Keep saved button + setup guide + reveal toggle.
                    model.Email.BeginReplaceEmailSecretCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.ShowSavedEmailSecretChip).IsFalse();
                    await Assert.That(model.Email.ShowEmailSecretEditor).IsTrue();
                    await Assert.That(model.Email.ShowCancelReplaceEmailSecret).IsTrue();
                    await Assert.That(model.Email.ShowEmailHelpLink).IsTrue();
                    await Assert.That(model.Email.SecretPlaceholder).DoesNotContain("keep saved");
                    await Assert.That(model.Email.SecretPasswordChar).IsEqualTo('•');
                    model.Email.ToggleRevealEmailSecretCommand.Execute(null);
                    await Assert.That(model.Email.SecretPasswordChar).IsEqualTo('\0');

                    model.Email.CancelReplaceEmailSecretCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.ShowSavedEmailSecretChip).IsTrue();
                    await Assert.That(model.Email.ShowEmailSecretEditor).IsFalse();

                    model.CancelEditEmailAccountCommand.Execute(null);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsEmailEditorOpen).IsFalse();
                    await Assert.That(model.Email.ShowSavedEmailRow).IsTrue();

                    var projectId = Guid.NewGuid();
                    await notifications.SetProjectOverrideAsync(
                        projectId,
                        NotificationProjectOverrideMode.Muted,
                        CancellationToken.None).ConfigureAwait(true);
                    await Assert.That(notifications.State.Settings.ProjectOverrides![projectId])
                        .IsEqualTo(NotificationProjectOverrideMode.Muted);

                    // Remove clears account and returns cleanly to the empty state card with no banner.
                    await model.RemoveEmailAccountCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.HasConfiguredEmailAccount).IsFalse();
                    await Assert.That(model.Email.ShowEmptyEmailState).IsTrue();
                    await Assert.That(model.NotificationStatus).IsNull();
                }
                finally
                {
                    window.Close();
                    workspace.Dispose();
                }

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
    public async Task ReopeningWithSavedEmailDisplaysAccountStatusRowImmediatelyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-desktop-notif-reopen-{Guid.NewGuid():N}");
        try
        {
            var notifStore = new NotificationSettingsStore(
                new NotificationSettingsStoreOptions(Path.Combine(root, "notifications.json")));
            var credStore = new StubCredentialStore();
            var credId = Guid.NewGuid();
            await credStore.SaveAsync(credId, "app-pass", false, CancellationToken.None).ConfigureAwait(false);
            notifStore.Write(new NotificationSettings(
                Enabled: true,
                Email: new EmailNotificationSettings(
                    Enabled: true,
                    Preset: EmailProviderPreset.Gmail,
                    SmtpHost: "smtp.gmail.com",
                    SmtpPort: 587,
                    SecurityMode: EmailSmtpSecurityMode.StartTls,
                    FromAddress: "saved@gmail.com",
                    CredentialId: credId)));

            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json"))),
                    new AppearanceFixture());
                var runtimeFixture = new RuntimeFixture();
                using var runtime = runtimeFixture.CreateService();
                using var workspaceFixture = new WorkspaceFixture();
                var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
                using var activity = new AgentActivityService(
                    new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(root, "activity.json"))),
                    clock);
                var fakeChannel = new StubEmailChannel();
                using var notifications = new NotificationCoordinator(
                    notifStore,
                    credStore,
                    activity,
                    [fakeChannel,],
                    clock,
                    TimeZoneInfo.Utc);

                var workspace = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    workspaceFixture.Service,
                    appearance,
                    activity: activity,
                    notifications: notifications);
                var model = workspace.Notifications;
                var settings = new RuntimeSettingsView() { DataContext = workspace, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                try
                {
                    settings.SelectNotifications();
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.Email.HasConfiguredEmailAccount).IsTrue();
                    await Assert.That(model.Email.ShowSavedEmailRow).IsTrue();
                    await Assert.That(model.Email.ShowEmptyEmailState).IsFalse();
                    await Assert.That(model.IsEmailEditorOpen).IsFalse();
                    await Assert.That(model.Email.SavedEmailAddressDisplay).IsEqualTo("saved@gmail.com");
                    await Assert.That(model.Email.IsEmailAccountConnected).IsTrue();
                    await Assert.That(model.NotificationStatus).IsNull();
                }
                finally
                {
                    window.Close();
                    workspace.Dispose();
                }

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
    public async Task NotificationChangesPreserveDraftUntilCancelAndStopAfterDisposalAsync()
    {
        var root = Directory.CreateTempSubdirectory("devagents-notification-draft-");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
                using var activity = new AgentActivityService(
                    new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(root.FullName, "activity.json"))),
                    clock);
                var store = new NotificationSettingsStore(
                    new NotificationSettingsStoreOptions(Path.Combine(root.FullName, "notifications.json")));
                using var service = new NotificationCoordinator(
                    store, new StubCredentialStore(), activity, [new StubEmailChannel(),], clock, TimeZoneInfo.Utc);
                var model = new NotificationSettingsViewModel(service);
                using (model)
                {
                    model.StartMonitoring();
                    model.OpenEmailEditorCommand.Execute(null);
                    model.Email.FromAddress = "draft@gmail.com";
                    model.Email.SecretInput = "draft-secret";
                    var current = service.State.Settings;
                    var saved = current.EffectiveEmail with { FromAddress = "saved@gmail.com", };
                    await service.UpdateSettingsAsync(current with { Email = saved, }).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.Email.SavedEmailAddressDisplay).IsEqualTo("saved@gmail.com");
                    await Assert.That(model.Email.FromAddress).IsEqualTo("draft@gmail.com");
                    await Assert.That(model.Email.SecretInput).IsEqualTo("draft-secret");

                    model.CancelEditEmailAccountCommand.Execute(null);
                    await Assert.That(model.Email.FromAddress).IsEqualTo("saved@gmail.com");
                    await Assert.That(model.Email.SecretInput).IsNullOrEmpty();
                }

                var settings = service.State.Settings;
                await service.UpdateSettingsAsync(settings with { Enabled = !settings.Enabled, }).ConfigureAwait(true);
                Dispatcher.UIThread.RunJobs();
                await Assert.That(model.NotificationsEnabled).IsEqualTo(settings.Enabled);
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            root.Delete(true);
        }
    }

    private sealed class StubCredentialStore : IHostCredentialStore
    {
        private readonly Dictionary<Guid, HostCredential> _items = [];

        public Task<IAsyncDisposable> ClaimAsync(Guid id, CancellationToken cancellationToken)
        {
            return Task.FromResult<IAsyncDisposable>(new NoopDisposable());
        }

        public Task<HostCredential?> ReadAsync(Guid id, CancellationToken cancellationToken)
        {
            return Task.FromResult(_items.GetValueOrDefault(id));
        }

        public Task<HostCredential?> ReadLegacyGitHubAsync(Guid id, CancellationToken cancellationToken)
        {
            return Task.FromResult<HostCredential?>(null);
        }

        public Task<bool> SaveAsync(Guid id, string token, bool allowSessionOnly, CancellationToken cancellationToken)
        {
            _items[id] = new(token, false);
            return Task.FromResult(false);
        }

        public Task<bool> SaveAsync(Guid id, HostCredential credential, bool allowSessionOnly, CancellationToken cancellationToken)
        {
            _items[id] = credential;
            return Task.FromResult(false);
        }

        public Task DeleteAsync(Guid id, CancellationToken cancellationToken)
        {
            _items.Remove(id);
            return Task.CompletedTask;
        }

        private sealed class NoopDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class StubEmailChannel : INotificationChannel
    {
        public NotificationChannelKind Kind
        {
            get
            {
                return NotificationChannelKind.Email;
            }
        }

        public int SentCount { get; private set; }

        public Task<NotificationChannelSendResult> SendAsync(
            NotificationDispatchItem item,
            NotificationSettings settings,
            string? secret,
            CancellationToken cancellationToken)
        {
            SentCount++;
            return Task.FromResult(new NotificationChannelSendResult(true, "Test email sent."));
        }
    }
}