// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsStoreTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Infrastructure.Notifications;

namespace DevAgents.Tests;

internal sealed class NotificationSettingsStoreTests
{
    [Test]
    public async Task RoundTripPreservesSettingsAndHandlesMissingFileAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-notif-store-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "notifications.json");
        try
        {
            var store = new NotificationSettingsStore(new NotificationSettingsStoreOptions(path));
            var initial = store.Read();
            await Assert.That(initial.Enabled).IsFalse();
            await Assert.That(initial.EffectiveEmail.Preset).IsEqualTo(EmailProviderPreset.Gmail);

            var projectId = Guid.NewGuid();
            var credId = Guid.NewGuid();
            var overrides = new Dictionary<Guid, NotificationProjectOverrideMode>();
            overrides[projectId] = NotificationProjectOverrideMode.Muted;
            var updated = new NotificationSettings(
                Enabled: true,
                EnabledCategories: NotificationEventCategory.ActionRequired | NotificationEventCategory.TaskFailed,
                PrivacyLevel: NotificationPrivacyLevel.Minimal,
                SuppressWhenWindowFocused: false,
                GracePeriodSeconds: 45,
                CoalesceWindowSeconds: 15,
                Email: new EmailNotificationSettings(
                    Enabled: true,
                    Preset: EmailProviderPreset.QQMail,
                    SmtpHost: "smtp.qq.com",
                    SmtpPort: 465,
                    SecurityMode: EmailSmtpSecurityMode.SslOnConnect,
                    Username: "user@qq.com",
                    FromAddress: "user@qq.com",
                    FromDisplayName: "My DevAgents",
                    SendToSelf: false,
                    ToAddress: "inbox@example.com",
                    CredentialId: credId),
                QuietHours: new NotificationQuietHoursSettings(true, 23, 30, 7, 15, true),
                Digest: new NotificationDigestSettings(
                    NotificationDigestFrequency.Weekly,
                    DayOfWeek.Friday,
                    17,
                    30,
                    SkipWhenEmpty: false,
                    LastSentAtUtc: new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero)),
                ProjectOverrides: overrides);

            store.Write(updated);
            var reloaded = store.Read();
            await Assert.That(reloaded).IsEqualTo(updated);
            await Assert.That(reloaded.EffectiveEmail.CredentialId).IsEqualTo(credId);
            await Assert.That(reloaded.ProjectOverrides![projectId]).IsEqualTo(NotificationProjectOverrideMode.Muted);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}