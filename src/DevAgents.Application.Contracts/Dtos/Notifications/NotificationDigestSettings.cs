// -----------------------------------------------------------------------
// <copyright file="NotificationDigestSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Configures deterministic scheduled activity digest emails.</summary>
public sealed record NotificationDigestSettings(
    NotificationDigestFrequency Frequency = NotificationDigestFrequency.Off,
    DayOfWeek WeeklyDay = DayOfWeek.Monday,
    int LocalHour = 18,
    int LocalMinute = 0,
    bool SkipWhenEmpty = true,
    DateTimeOffset? LastSentAtUtc = null);