// -----------------------------------------------------------------------
// <copyright file="NotificationQuietHoursEvaluator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

internal static class NotificationQuietHoursEvaluator
{
    public static bool IsInQuietHours(in DateTimeOffset localTime, NotificationQuietHoursSettings quietHours)
    {
        ArgumentNullException.ThrowIfNull(quietHours);
        if (!quietHours.Enabled)
        {
            return false;
        }

        var currentMinutes = (Math.Clamp(localTime.Hour, 0, 23) * 60) + Math.Clamp(localTime.Minute, 0, 59);
        var startMinutes = (Math.Clamp(quietHours.StartHour, 0, 23) * 60) + Math.Clamp(quietHours.StartMinute, 0, 59);
        var endMinutes = (Math.Clamp(quietHours.EndHour, 0, 23) * 60) + Math.Clamp(quietHours.EndMinute, 0, 59);
        if (startMinutes == endMinutes)
        {
            return false;
        }

        if (startMinutes < endMinutes)
        {
            return currentMinutes >= startMinutes && currentMinutes < endMinutes;
        }

        // Overnight span (for example 22:00 to 08:00).
        return currentMinutes >= startMinutes || currentMinutes < endMinutes;
    }
}