// -----------------------------------------------------------------------
// <copyright file="NotificationDigestScheduleEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

internal static class NotificationDigestScheduleEvaluator
{
    public static bool IsDue(in DateTimeOffset nowUtc, TimeZoneInfo localZone, NotificationDigestSettings digest)
    {
        ArgumentNullException.ThrowIfNull(localZone);
        ArgumentNullException.ThrowIfNull(digest);
        if (digest.Frequency == NotificationDigestFrequency.Off)
        {
            return false;
        }

        var lastScheduledUtc = GetMostRecentScheduledUtc(nowUtc, localZone, digest);
        return digest.LastSentAtUtc is null || digest.LastSentAtUtc.Value < lastScheduledUtc;
    }

    public static DateTimeOffset GetMostRecentScheduledUtc(
        in DateTimeOffset nowUtc,
        TimeZoneInfo localZone,
        NotificationDigestSettings digest)
    {
        ArgumentNullException.ThrowIfNull(localZone);
        ArgumentNullException.ThrowIfNull(digest);
        var localNow = TimeZoneInfo.ConvertTime(nowUtc, localZone);
        var hour = Math.Clamp(digest.LocalHour, 0, 23);
        var minute = Math.Clamp(digest.LocalMinute, 0, 59);
        var candidateDate = localNow.Date;
        if (digest.Frequency == NotificationDigestFrequency.Weekly)
        {
            var daysBack = ((int)localNow.DayOfWeek - (int)digest.WeeklyDay + 7) % 7;
            candidateDate = candidateDate.AddDays(-daysBack);
        }

        var candidateLocal = CreateLocalDateTimeOffset(candidateDate, hour, minute, localZone);
        if (candidateLocal > localNow)
        {
            candidateDate = digest.Frequency == NotificationDigestFrequency.Weekly
                ? candidateDate.AddDays(-7)
                : candidateDate.AddDays(-1);
            candidateLocal = CreateLocalDateTimeOffset(candidateDate, hour, minute, localZone);
        }

        return candidateLocal.ToUniversalTime();
    }

    private static DateTimeOffset CreateLocalDateTimeOffset(in DateTime date, int hour, int minute, TimeZoneInfo localZone)
    {
        var unspecified = new DateTime(date.Year, date.Month, date.Day, hour, minute, 0, DateTimeKind.Unspecified);
        if (localZone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        var offset = localZone.GetUtcOffset(unspecified);
        return new(unspecified, offset);
    }
}