// -----------------------------------------------------------------------
// <copyright file="NotificationPolicyTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;

namespace DevAgents.Tests;

internal sealed class NotificationPolicyTests
{
    [Test]
    public async Task ClassifierRespectsProjectOverridesAndCategoriesAsync()
    {
        var mutedProject = Guid.NewGuid();
        var actionOnlyProject = Guid.NewGuid();
        var inheritedProject = Guid.NewGuid();

        var settings = new NotificationSettings(
            Enabled: true,
            EnabledCategories: NotificationEventCategory.Default,
            ProjectOverrides: new Dictionary<Guid, NotificationProjectOverrideMode>()
            {
                [mutedProject] = NotificationProjectOverrideMode.Muted,
                [actionOnlyProject] = NotificationProjectOverrideMode.ActionRequiredOnly,
            });

        await Assert.That(NotificationEventClassifier.IsCategoryAllowed(
            settings, mutedProject, NotificationEventCategory.ActionRequired)).IsFalse();
        await Assert.That(NotificationEventClassifier.IsCategoryAllowed(
            settings, actionOnlyProject, NotificationEventCategory.ActionRequired)).IsTrue();
        await Assert.That(NotificationEventClassifier.IsCategoryAllowed(
            settings, actionOnlyProject, NotificationEventCategory.TaskCompleted)).IsFalse();
        await Assert.That(NotificationEventClassifier.IsCategoryAllowed(
            settings, inheritedProject, NotificationEventCategory.TaskCompleted)).IsTrue();
        await Assert.That(NotificationEventClassifier.IsCategoryAllowed(
            settings, inheritedProject, NotificationEventCategory.Informational)).IsFalse();
    }

    [Test]
    public async Task QuietHoursHandlesOvernightAndSameDaySpansAsync()
    {
        var overnight = new NotificationQuietHoursSettings(true, 22, 0, 8, 0);
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 28, 23, 15, 0, TimeSpan.Zero), overnight)).IsTrue();
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 29, 7, 59, 0, TimeSpan.Zero), overnight)).IsTrue();
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 29, 8, 0, 0, TimeSpan.Zero), overnight)).IsFalse();
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 29, 14, 0, 0, TimeSpan.Zero), overnight)).IsFalse();

        var sameDay = new NotificationQuietHoursSettings(true, 12, 0, 14, 0);
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 28, 12, 30, 0, TimeSpan.Zero), sameDay)).IsTrue();
        await Assert.That(NotificationQuietHoursEvaluator.IsInQuietHours(
            new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero), sameDay)).IsFalse();
    }

    [Test]
    public async Task DigestScheduleEvaluatorHandlesDailyWeeklyAndPreventsDuplicatesAsync()
    {
        var daily = new NotificationDigestSettings(NotificationDigestFrequency.Daily, DayOfWeek.Monday, 18, 0);
        var beforeSchedule = new DateTimeOffset(2026, 12, 28, 17, 59, 0, TimeSpan.Zero);
        var afterSchedule = new DateTimeOffset(2026, 12, 28, 18, 5, 0, TimeSpan.Zero);

        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(afterSchedule, TimeZoneInfo.Utc, daily)).IsTrue();
        var sentToday = daily with { LastSentAtUtc = new DateTimeOffset(2026, 12, 28, 18, 1, 0, TimeSpan.Zero), };
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(afterSchedule, TimeZoneInfo.Utc, sentToday)).IsFalse();

        var sentYesterday = daily with { LastSentAtUtc = new DateTimeOffset(2026, 12, 27, 18, 1, 0, TimeSpan.Zero), };
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(beforeSchedule, TimeZoneInfo.Utc, sentYesterday)).IsFalse();
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(afterSchedule, TimeZoneInfo.Utc, sentYesterday)).IsTrue();

        var weekly = new NotificationDigestSettings(NotificationDigestFrequency.Weekly, DayOfWeek.Monday, 9, 0);
        var mondayAfter = new DateTimeOffset(2026, 12, 28, 9, 30, 0, TimeSpan.Zero);
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(mondayAfter, TimeZoneInfo.Utc, weekly)).IsTrue();
        var weeklySent = weekly with { LastSentAtUtc = new DateTimeOffset(2026, 12, 28, 9, 1, 0, TimeSpan.Zero), };
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(mondayAfter.AddDays(2), TimeZoneInfo.Utc, weeklySent)).IsFalse();
        await Assert.That(NotificationDigestScheduleEvaluator.IsDue(mondayAfter.AddDays(7), TimeZoneInfo.Utc, weeklySent)).IsTrue();
    }
}