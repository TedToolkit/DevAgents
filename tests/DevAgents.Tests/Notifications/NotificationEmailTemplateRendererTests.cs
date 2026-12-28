// -----------------------------------------------------------------------
// <copyright file="NotificationEmailTemplateRendererTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;

namespace DevAgents.Tests;

internal sealed class NotificationEmailTemplateRendererTests
{
    [Test]
    public async Task StandardAndMinimalModesRenderThreadHeadersAndHtmlEscapingAsync()
    {
        var projectId = Guid.NewGuid();
        var now = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var entry = new NotificationAlertEntry(
            NotificationEventCategory.ActionRequired,
            "TedToolkit/DevAgents",
            projectId,
            "&12",
            "Approve <script>alert(1)</script> PR",
            "Waiting for owner approval",
            now,
            ProjectObjectKind.Task,
            12);

        var standard = NotificationEmailTemplateRenderer.RenderInstantAlert(entry, NotificationPrivacyLevel.Standard, now);
        await Assert.That(standard.Subject).Contains("TedToolkit/DevAgents &12");
        await Assert.That(standard.HtmlBody).DoesNotContain("<script>");
        await Assert.That(standard.HtmlBody).Contains("&lt;script&gt;");
        await Assert.That(standard.ThreadHeaders).IsNotNull();
        await Assert.That(standard.ThreadHeaders!.InReplyTo).IsEqualTo($"<task-{projectId:N}-Task-12@devagents.local>");

        var minimal = NotificationEmailTemplateRenderer.RenderInstantAlert(entry, NotificationPrivacyLevel.Minimal, now);
        await Assert.That(minimal.Subject).DoesNotContain("TedToolkit/DevAgents");
        await Assert.That(minimal.PlainTextBody).DoesNotContain("Approve");
        await Assert.That(minimal.PlainTextBody).Contains("1 item requires your attention");
    }

    [Test]
    public async Task DigestAndCoalescedRenderAllSectionsCleanlyAsync()
    {
        var now = new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero);
        var projectId = Guid.NewGuid();
        var e1 = new NotificationAlertEntry(NotificationEventCategory.ActionRequired, "RepoA", projectId, "&1", "Needs approval", "", now);
        var e2 = new NotificationAlertEntry(NotificationEventCategory.TaskCompleted, "RepoB", projectId, "&2", "Merged PR", "", now);
        var e3 = new NotificationAlertEntry(NotificationEventCategory.TaskFailed, "RepoA", projectId, "&3", "Build failed", "", now);

        var coalesced = NotificationEmailTemplateRenderer.RenderCoalescedAlerts([e1, e2,], NotificationPrivacyLevel.Standard, now);
        await Assert.That(coalesced.Subject).Contains("2 notifications across 2 project(s)");

        var digest = NotificationEmailTemplateRenderer.RenderDigest([e1,], [e2,], [e3,], NotificationPrivacyLevel.Standard, now);
        await Assert.That(digest.PlainTextBody).Contains("Action Required (Unresolved) (1)");
        await Assert.That(digest.PlainTextBody).Contains("Completed (1)");
        await Assert.That(digest.PlainTextBody).Contains("Failed / Blocked (1)");
    }
}