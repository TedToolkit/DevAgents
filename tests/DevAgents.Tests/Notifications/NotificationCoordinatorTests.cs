// -----------------------------------------------------------------------
// <copyright file="NotificationCoordinatorTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Activity;
using DevAgents.Application.Connections;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Notifications;

namespace DevAgents.Tests;

internal sealed class NotificationCoordinatorTests
{
    private static AgentActivityTarget SampleTarget(in Guid projectStateId = default, int taskId = 1)
    {
        return new(
            "C:/workspace",
            projectStateId == Guid.Empty ? Guid.NewGuid() : projectStateId,
            new RepositoryIdentity(RepositoryPlatform.GitHub, new Uri("https://api.github.com/"), 42),
            "TedToolkit/DevAgents",
            ProjectObjectKind.Task,
            taskId);
    }

    private static NotificationSettings EnabledEmailSettings(
        int graceSeconds = 60,
        int coalesceSeconds = 0,
        bool suppressFocused = true)
    {
        return new(
            Enabled: true,
            EnabledCategories: NotificationEventCategory.Default,
            PrivacyLevel: NotificationPrivacyLevel.Standard,
            SuppressWhenWindowFocused: suppressFocused,
            GracePeriodSeconds: graceSeconds,
            CoalesceWindowSeconds: coalesceSeconds,
            Email: new EmailNotificationSettings(
                Enabled: true,
                Preset: EmailProviderPreset.CustomSmtp,
                SmtpHost: "smtp.example.com",
                SmtpPort: 587,
                FromAddress: "bot@example.com",
                SendToSelf: true));
    }

    [Test]
    public async Task IgnoresStartupHistoryAndSuppressesResolvedOrFocusedAlertsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-notif-coord-{Guid.NewGuid():N}");
        try
        {
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
            using var activity = new AgentActivityService(
                new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(root, "activity.json"))),
                clock);
            var target = SampleTarget();
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Architect,
                    AgentActivityEventKind.ProposalPendingApproval,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "hist:1",
                    SubjectTitle: "Old history"),
                CancellationToken.None).ConfigureAwait(false);

            var store = new NotificationSettingsStore(new NotificationSettingsStoreOptions(Path.Combine(root, "notifications.json")));
            store.Write(EnabledEmailSettings(graceSeconds: 60, coalesceSeconds: 0, suppressFocused: true));
            var credentials = new InMemoryCredentialStore();
            var channel = new FakeEmailChannel();
            using var coordinator = new NotificationCoordinator(store, credentials, activity, [channel,], clock, TimeZoneInfo.Utc);

            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(0);

            // 1. Focused window suppresses instant alerts.
            coordinator.SetWindowFocused(true);
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Implementer,
                    AgentActivityEventKind.TaskFailed,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "task:1",
                    SubjectTitle: "Focused failure"),
                CancellationToken.None).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(65));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(0);

            // 2. Resolved within grace period cancels email.
            coordinator.SetWindowFocused(false);
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Architect,
                    AgentActivityEventKind.ProposalPendingApproval,
                    AgentActivityAttention.ActionRequired,
                    target,
                    ReplacementKey: "prop:2",
                    SubjectTitle: "Quickly approved"),
                CancellationToken.None).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(30));
            await activity.ResolveByKeyAsync("prop:2", AgentActivityAttention.Resolved, CancellationToken.None).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(40));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(0);

            // 3. Unresolved after grace period sends email.
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(),
                    default,
                    AgentActivityRole.Implementer,
                    AgentActivityEventKind.TaskCompleted,
                    AgentActivityAttention.Informational,
                    target,
                    ReplacementKey: "task:3",
                    SubjectTitle: "PR Merged"),
                CancellationToken.None).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(65));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(1);
            await Assert.That(channel.Sent[0].Subject).Contains("PR Merged");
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
    public async Task CoalescesBurstAlertsSavesCredentialsAndSupportsTestAndDigestAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-notif-burst-{Guid.NewGuid():N}");
        try
        {
            var clock = new RuntimeTestClock(new DateTimeOffset(2026, 12, 28, 17, 50, 0, TimeSpan.Zero));
            using var activity = new AgentActivityService(
                new AgentActivityStore(new AgentActivityStoreOptions(Path.Combine(root, "activity.json"))),
                clock);
            var store = new NotificationSettingsStore(new NotificationSettingsStoreOptions(Path.Combine(root, "notifications.json")));
            var credentials = new InMemoryCredentialStore();
            var channel = new FakeEmailChannel();
            using var coordinator = new NotificationCoordinator(store, credentials, activity, [channel,], clock, TimeZoneInfo.Utc);

            var configured = EnabledEmailSettings(graceSeconds: 10, coalesceSeconds: 30, suppressFocused: true) with
            {
                Digest = new(
                    NotificationDigestFrequency.Daily,
                    DayOfWeek.Monday,
                    18,
                    0,
                    LastSentAtUtc: clock.GetUtcNow().AddHours(-1)),
            };
            var state = await coordinator.UpdateSettingsAsync(configured, "app-password-123", false, CancellationToken.None)
                .ConfigureAwait(false);
            await Assert.That(state.HasStoredCredential).IsTrue();

            var testResult = await coordinator.SendTestEmailAsync(cancellationToken: CancellationToken.None).ConfigureAwait(false);
            await Assert.That(testResult.Succeeded).IsTrue();
            await Assert.That(channel.LastSecret).IsEqualTo("app-password-123");

            var target = SampleTarget();
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(), default, AgentActivityRole.Implementer,
                    AgentActivityEventKind.TaskFailed, AgentActivityAttention.ActionRequired, target, SubjectTitle: "Alert 1"),
                CancellationToken.None).ConfigureAwait(false);
            await activity.PublishAsync(
                new AgentActivityMessage(
                    Guid.NewGuid(), default, AgentActivityRole.Implementer,
                    AgentActivityEventKind.TaskCompleted, AgentActivityAttention.Informational, target, SubjectTitle: "Alert 2"),
                CancellationToken.None).ConfigureAwait(false);

            clock.Advance(TimeSpan.FromSeconds(35));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(2);
            await Assert.That(channel.Sent[1].Subject).Contains("2 notifications");

            // Advance past 18:00 daily digest window.
            clock.Advance(TimeSpan.FromMinutes(15));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(3);
            await Assert.That(channel.Sent[2].Kind).IsEqualTo(NotificationDispatchKind.Digest);

            // Second cycle does not duplicate digest.
            clock.Advance(TimeSpan.FromMinutes(5));
            await coordinator.ProcessPendingCycleAsync(CancellationToken.None).ConfigureAwait(false);
            await Assert.That(channel.Sent.Count).IsEqualTo(3);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private sealed class InMemoryCredentialStore : IHostCredentialStore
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

    private sealed class FakeEmailChannel : INotificationChannel
    {
        public NotificationChannelKind Kind
        {
            get
            {
                return NotificationChannelKind.Email;
            }
        }

        public List<NotificationDispatchItem> Sent { get; } = [];

        public string? LastSecret { get; private set; }

        public Task<NotificationChannelSendResult> SendAsync(
            NotificationDispatchItem item,
            NotificationSettings settings,
            string? secret,
            CancellationToken cancellationToken)
        {
            LastSecret = secret;
            Sent.Add(item);
            return Task.FromResult(new NotificationChannelSendResult(true, "Sent"));
        }
    }
}