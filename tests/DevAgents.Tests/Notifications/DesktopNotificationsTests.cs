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
using DevAgents.Application.EngineeringTools;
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
                var tools = new EngineeringToolsService(new StubPassenger());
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

                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    tools,
                    workspaceFixture.Service,
                    appearance,
                    activity: activity,
                    notifications: notifications);
                var settings = new RuntimeSettingsView() { DataContext = model, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();

                try
                {
                    settings.SelectNotifications();
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.EmailSecretPlaceholder).DoesNotContain("vault");

                    // Typing a QQ address auto-detects QQMail preset, keeps advanced collapsed, and provides help URL.
                    model.EmailFromAddress = "me@qq.com";
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(model.EmailProviderPresetIndex).IsEqualTo((int)EmailProviderPreset.QQMail);
                    await Assert.That(model.EmailSmtpHost).IsEqualTo("smtp.qq.com");
                    await Assert.That(model.EmailSmtpPort).IsEqualTo(465);
                    await Assert.That(model.IsEmailAdvancedExpanded).IsFalse();
                    await Assert.That(model.HasEmailProviderHelpUrl).IsTrue();
                    await Assert.That(model.EmailProviderHelpUrl).IsEqualTo("https://service.mail.qq.com/detail/0/75");
                    await Assert.That(model.EmailDetectionSummary).Contains("smtp.qq.com:465");

                    // Unknown domain automatically switches to CustomSmtp and expands Advanced settings.
                    model.EmailFromAddress = "me@mycompany.org";
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.EmailProviderPresetIndex).IsEqualTo((int)EmailProviderPreset.CustomSmtp);
                    await Assert.That(model.IsEmailAdvancedExpanded).IsTrue();
                    await Assert.That(model.HasEmailProviderHelpUrl).IsFalse();

                    var presetSelector = settings.FindControl<ComboBox>("EmailPresetSelector")!;
                    presetSelector.SelectedIndex = (int)EmailProviderPreset.QQMail;
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsEmailAdvancedExpanded).IsFalse();

                    var saveButton = settings.FindControl<Button>("SaveNotificationsButton")!;
                    await Assert.That(saveButton.Classes.Contains("primary")).IsTrue();

                    model.NotificationsEnabled = true;
                    model.EmailNotificationsEnabled = true;
                    model.EmailFromAddress = "me@qq.com";
                    model.EmailSecretInput = "qq-auth-code";
                    await model.SaveNotificationSettingsCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();

                    await Assert.That(notifications.State.Settings.Enabled).IsTrue();
                    await Assert.That(notifications.State.HasStoredCredential).IsTrue();
                    await Assert.That(model.EmailSecretPlaceholder).Contains("vault");

                    var projectId = Guid.NewGuid();
                    await notifications.SetProjectOverrideAsync(
                        projectId,
                        NotificationProjectOverrideMode.Muted,
                        CancellationToken.None).ConfigureAwait(true);
                    await Assert.That(notifications.State.Settings.ProjectOverrides![projectId])
                        .IsEqualTo(NotificationProjectOverrideMode.Muted);

                    await model.SendTestEmailCommand.ExecuteAsync(null).ConfigureAwait(true);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(fakeChannel.SentCount).IsEqualTo(1);
                }
                finally
                {
                    window.Close();
                    model.Dispose();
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

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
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