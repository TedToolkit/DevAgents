// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDurationConverter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Data.Converters;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class TaskWorkflowDurationConverter : IValueConverter
{
    internal static TimeSpan? Recorded(TaskWorkflowAttempt attempt)
    {
        if (attempt.FinishedAt is { } finished && finished >= attempt.StartedAt)
        {
            return finished - attempt.StartedAt;
        }

        if (attempt.State != TaskWorkflowAttemptState.Running || attempt.FinishedAt is not null)
        {
            return null;
        }

        var elapsed = DateTimeOffset.UtcNow - attempt.StartedAt;
        return elapsed >= TimeSpan.Zero ? elapsed : TimeSpan.Zero;
    }

    internal static TimeSpan? Total(IEnumerable<TimeSpan?> durations)
    {
        TimeSpan? total = null;
        foreach (var duration in durations.OfType<TimeSpan>())
        {
            total = (total ?? TimeSpan.Zero) + duration;
        }

        return total;
    }

    internal static string Format(TimeSpan? duration)
    {
        return duration is { } value
            ? TimeSpan.FromSeconds(Math.Floor(value.TotalSeconds)).ToString("c", CultureInfo.InvariantCulture) : "";
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return Format(value is TaskWorkflowAttempt attempt ? Recorded(attempt) : null);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}