// -----------------------------------------------------------------------
// <copyright file="NotificationEmailTemplateRenderer.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Text;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

internal static class NotificationEmailTemplateRenderer
{
    public static NotificationAlertEntry FromActivityMessage(AgentActivityMessage message, NotificationEventCategory category)
    {
        ArgumentNullException.ThrowIfNull(message);
        var target = message.Target;
        var projectName = string.IsNullOrWhiteSpace(target.ProjectName) ? "Repository" : target.ProjectName.Trim();
        var objectRef = FormatObjectReference(target);
        var title = !string.IsNullOrWhiteSpace(message.SubjectTitle)
            ? message.SubjectTitle.Trim()
            : FormatEventLabel(message.EventKind);
        var detail = !string.IsNullOrWhiteSpace(message.Detail)
            ? message.Detail.Trim()
            : FormatEventLabel(message.EventKind);
        return new(
            category,
            projectName,
            target.ProjectStateId,
            objectRef,
            title,
            detail,
            message.Timestamp,
            target.ObjectKind,
            target.ObjectId,
            message.ReplacementKey);
    }

    public static NotificationAlertEntry FromOperationalBlocker(
        NotificationOperationalBlocker blocker,
        in DateTimeOffset timestampUtc)
    {
        ArgumentNullException.ThrowIfNull(blocker);
        var projectName = string.IsNullOrWhiteSpace(blocker.ProjectName) ? "DevAgents" : blocker.ProjectName.Trim();
        return new(
            NotificationEventCategory.OperationalBlocker,
            projectName,
            blocker.ProjectStateId,
            "",
            blocker.Title.Trim(),
            blocker.Detail.Trim(),
            timestampUtc,
            ReplacementKey: blocker.Key,
            ProviderUrl: blocker.ProviderUrl);
    }

    public static NotificationDispatchItem RenderInstantAlert(
        NotificationAlertEntry entry,
        NotificationPrivacyLevel privacy,
        in DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var headers = BuildThreadHeaders(entry);
        if (privacy == NotificationPrivacyLevel.Minimal)
        {
            var categoryLabel = FormatCategoryLabel(entry.Category);
            var minimalSubject = $"[DevAgents] {categoryLabel} notification";
            var minimalPlain = $"""
                DevAgents Notification ({categoryLabel})

                1 item requires your attention.
                Open DevAgents Desktop to inspect and respond.
                """;
            var minimalHtml = WrapHtml(
                minimalSubject,
                $"<p><strong>{Encode(categoryLabel)}</strong>: 1 item requires your attention.</p>"
                + "<p>Open DevAgents Desktop to inspect and respond.</p>");
            return new(Guid.NewGuid(), NotificationDispatchKind.InstantAlert, minimalSubject, minimalPlain, minimalHtml, headers, nowUtc);
        }

        var prefix = string.IsNullOrEmpty(entry.ObjectReference)
            ? entry.ProjectName
            : $"{entry.ProjectName} {entry.ObjectReference}";
        var categoryTag = FormatCategoryLabel(entry.Category);
        var subject = $"[DevAgents] {categoryTag}: {prefix} — {Truncate(entry.Title, 80)}";

        var plain = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"{categoryTag}: {entry.Title}")
            .AppendLine(CultureInfo.InvariantCulture, $"Project: {entry.ProjectName}");
        if (!string.IsNullOrEmpty(entry.ObjectReference))
        {
            plain.AppendLine(CultureInfo.InvariantCulture, $"Target: {entry.ObjectReference}");
        }

        if (!string.IsNullOrWhiteSpace(entry.Detail))
        {
            plain.AppendLine().AppendLine(entry.Detail);
        }

        if (entry.ProviderUrl is not null)
        {
            plain.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"Link: {entry.ProviderUrl}");
        }

        plain.AppendLine().AppendLine("Open DevAgents Desktop to review or approve.");

        var htmlBody = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p><strong>{Encode(categoryTag)}</strong>: {Encode(entry.Title)}</p>")
            .Append("<ul>")
            .Append(CultureInfo.InvariantCulture, $"<li><strong>Project:</strong> {Encode(entry.ProjectName)}</li>");
        if (!string.IsNullOrEmpty(entry.ObjectReference))
        {
            htmlBody.Append(CultureInfo.InvariantCulture, $"<li><strong>Target:</strong> {Encode(entry.ObjectReference)}</li>");
        }

        htmlBody.Append("</ul>");
        if (!string.IsNullOrWhiteSpace(entry.Detail))
        {
            htmlBody.Append(CultureInfo.InvariantCulture, $"<p>{Encode(entry.Detail)}</p>");
        }

        if (entry.ProviderUrl is not null)
        {
            var safeUrl = Encode(entry.ProviderUrl.ToString());
            htmlBody.Append(CultureInfo.InvariantCulture, $"<p><a href=\"{safeUrl}\">Open in repository provider</a></p>");
        }

        htmlBody.Append("<p style=\"color:#64748b;font-size:12px;\">Open DevAgents Desktop to review or approve.</p>");
        return new(Guid.NewGuid(), NotificationDispatchKind.InstantAlert, subject, plain.ToString(),
            WrapHtml(subject, htmlBody.ToString()), headers, nowUtc);
    }

    public static NotificationDispatchItem RenderCoalescedAlerts(
        IReadOnlyList<NotificationAlertEntry> entries,
        NotificationPrivacyLevel privacy,
        in DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 1)
        {
            return RenderInstantAlert(entries[0], privacy, nowUtc);
        }

        if (privacy == NotificationPrivacyLevel.Minimal)
        {
            var minimalSubject = $"[DevAgents] {entries.Count} new notifications";
            var minimalPlain = $"DevAgents received {entries.Count} updates.\n\nOpen DevAgents Desktop to inspect and respond.";
            var minimalHtml = WrapHtml(minimalSubject,
                $"<p><strong>{entries.Count} updates</strong> require your attention.</p>"
                + "<p>Open DevAgents Desktop to inspect and respond.</p>");
            return new(Guid.NewGuid(), NotificationDispatchKind.InstantAlert, minimalSubject, minimalPlain, minimalHtml, null, nowUtc);
        }

        var projectCount = entries.Select(e => e.ProjectName).Distinct(StringComparer.Ordinal).Count();
        var subject = $"[DevAgents] {entries.Count} notifications across {projectCount} project(s)";
        var plain = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"DevAgents Summary ({entries.Count} alerts):")
            .AppendLine();
        var html = new StringBuilder()
            .Append(CultureInfo.InvariantCulture, $"<p><strong>{entries.Count} alerts</strong> were grouped:</p><ul>");
        foreach (var entry in entries)
        {
            var target = string.IsNullOrEmpty(entry.ObjectReference)
                ? entry.ProjectName
                : $"{entry.ProjectName} {entry.ObjectReference}";
            var cat = FormatCategoryLabel(entry.Category);
            plain.AppendLine(CultureInfo.InvariantCulture, $"- [{cat}] {target}: {entry.Title}");
            html.Append(CultureInfo.InvariantCulture, $"<li><strong>[{Encode(cat)}] {Encode(target)}</strong>: {Encode(entry.Title)}</li>");
        }

        html.Append("</ul><p style=\"color:#64748b;font-size:12px;\">Open DevAgents Desktop to review or approve.</p>");
        plain.AppendLine().AppendLine("Open DevAgents Desktop to review or approve.");
        return new(Guid.NewGuid(), NotificationDispatchKind.InstantAlert, subject, plain.ToString(),
            WrapHtml(subject, html.ToString()), null, nowUtc);
    }

    public static NotificationDispatchItem RenderDigest(
        IReadOnlyList<NotificationAlertEntry> actionRequired,
        IReadOnlyList<NotificationAlertEntry> completed,
        IReadOnlyList<NotificationAlertEntry> failedOrBlocked,
        NotificationPrivacyLevel privacy,
        in DateTimeOffset nowUtc)
    {
        var total = actionRequired.Count + completed.Count + failedOrBlocked.Count;
        var counts = $"{actionRequired.Count} pending, {completed.Count} completed, {failedOrBlocked.Count} failed";
        if (privacy == NotificationPrivacyLevel.Minimal)
        {
            var minimalSubject = $"[DevAgents] Activity Digest ({counts})";
            var minimalPlain = $"""
                DevAgents Activity Digest

                - Action required: {actionRequired.Count}
                - Completed: {completed.Count}
                - Failed / Blocked: {failedOrBlocked.Count}

                Open DevAgents Desktop for details.
                """;
            var minimalHtml = WrapHtml(minimalSubject,
                $"<ul><li><strong>Action required:</strong> {actionRequired.Count}</li>"
                + $"<li><strong>Completed:</strong> {completed.Count}</li>"
                + $"<li><strong>Failed / Blocked:</strong> {failedOrBlocked.Count}</li></ul>"
                + "<p>Open DevAgents Desktop for details.</p>");
            return new(Guid.NewGuid(), NotificationDispatchKind.Digest, minimalSubject, minimalPlain, minimalHtml, null, nowUtc);
        }

        var subject = $"[DevAgents] Activity Digest — {counts}";
        var plain = new StringBuilder();
        var html = new StringBuilder();
        if (total == 0)
        {
            plain.AppendLine("No new activity or pending action items.");
            html.Append("<p>No new activity or pending action items.</p>");
        }
        else
        {
            AppendDigestSection("Action Required (Unresolved)", actionRequired, plain, html);
            AppendDigestSection("Completed", completed, plain, html);
            AppendDigestSection("Failed / Blocked", failedOrBlocked, plain, html);
        }

        return new(Guid.NewGuid(), NotificationDispatchKind.Digest, subject, plain.ToString(),
            WrapHtml(subject, html.ToString()), null, nowUtc);
    }

    public static NotificationDispatchItem RenderTestEmail(in DateTimeOffset nowUtc)
    {
        const string subject = "[DevAgents] Test notification";
        var plain = $"""
            This is a test notification from DevAgents.

            If you received this message, your BYO Email notification configuration is working properly.
            Timestamp (UTC): {nowUtc:yyyy-MM-dd HH:mm:ss} UTC
            """;
        var timestamp = Encode(nowUtc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        var html = WrapHtml(subject,
            "<p>This is a test notification from <strong>DevAgents</strong>.</p>"
            + "<p>If you received this message, your BYO Email notification configuration is working properly.</p>"
            + $"<p style=\"color:#64748b;font-size:12px;\">Timestamp (UTC): {timestamp} UTC</p>");
        return new(Guid.NewGuid(), NotificationDispatchKind.Test, subject, plain, html, null, nowUtc);
    }

    internal static NotificationThreadHeaders? BuildThreadHeaders(NotificationAlertEntry entry)
    {
        if (entry.ProjectStateId == Guid.Empty || entry.ObjectKind is null || entry.ObjectId is null)
        {
            return null;
        }

        var rootId = $"<task-{entry.ProjectStateId:N}-{entry.ObjectKind.Value}-{entry.ObjectId.Value}@devagents.local>";
        var messageId = $"<msg-{Guid.NewGuid():N}@devagents.local>";
        return new(messageId, rootId, [rootId,]);
    }

    private static void AppendDigestSection(
        string heading,
        IReadOnlyList<NotificationAlertEntry> items,
        StringBuilder plain,
        StringBuilder html)
    {
        if (items.Count == 0)
        {
            return;
        }

        plain.AppendLine(CultureInfo.InvariantCulture, $"## {heading} ({items.Count})");
        html.Append(CultureInfo.InvariantCulture, $"<h3>{Encode(heading)} ({items.Count})</h3><ul>");
        foreach (var item in items)
        {
            var target = string.IsNullOrEmpty(item.ObjectReference)
                ? item.ProjectName
                : $"{item.ProjectName} {item.ObjectReference}";
            plain.AppendLine(CultureInfo.InvariantCulture, $"- {target}: {item.Title}");
            html.Append(CultureInfo.InvariantCulture, $"<li><strong>{Encode(target)}</strong>: {Encode(item.Title)}</li>");
        }

        plain.AppendLine();
        html.Append("</ul>");
    }

    private static string FormatObjectReference(AgentActivityTarget target)
    {
        if (target.ObjectKind is { } kind && target.ObjectId is { } id)
        {
            return kind switch
            {
                ProjectObjectKind.Issue => $"#{id}",
                ProjectObjectKind.Task => $"&{id}",
                ProjectObjectKind.Review => $"!{id}",
                _ => $"#{id}",
            };
        }

        return target.PreviewTaskId is { } previewId ? $"&{previewId}" : "";
    }

    private static string FormatCategoryLabel(NotificationEventCategory category)
    {
        return category switch
        {
            NotificationEventCategory.ActionRequired => "Action Required",
            NotificationEventCategory.TaskFailed => "Failed",
            NotificationEventCategory.TaskCompleted => "Completed",
            NotificationEventCategory.OperationalBlocker => "Blocker",
            _ => "Info",
        };
    }

    private static string FormatEventLabel(AgentActivityEventKind kind)
    {
        return kind switch
        {
            AgentActivityEventKind.ProposalPendingApproval => "Proposal pending approval",
            AgentActivityEventKind.IssueAnalysisNeedsInput => "Issue analysis needs input",
            AgentActivityEventKind.TaskPreparationNeedsInput => "Task preparation needs input",
            AgentActivityEventKind.TaskPreparationNeedsConfirmation => "Task preparation needs confirmation",
            AgentActivityEventKind.TaskValidationNeedsConfirmation => "Task validation needs confirmation",
            AgentActivityEventKind.TaskRecoveryNeedsAttention => "Task recovery needs attention",
            AgentActivityEventKind.TaskFailed => "Task failed",
            AgentActivityEventKind.TaskPreparationFailed => "Task preparation failed",
            AgentActivityEventKind.IssueAnalysisFailed => "Issue analysis failed",
            AgentActivityEventKind.TaskCompleted => "Task completed",
            _ => kind.ToString(),
        };
    }

    private static string WrapHtml(string title, string bodyHtml)
    {
        const string bodyStyle =
            "font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Roboto,sans-serif;"
            + "color:#1e293b;line-height:1.5;max-width:640px;margin:0 auto;padding:16px;";
        return $"""
            <!DOCTYPE html>
            <html>
            <head><meta charset="utf-8"><title>{Encode(title)}</title></head>
            <body style="{bodyStyle}">
            {bodyHtml}
            </body>
            </html>
            """;
    }

    private static string Encode(string value)
    {
        return WebUtility.HtmlEncode(value);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : $"{value.AsSpan(0, maxLength - 1)}…";
    }
}