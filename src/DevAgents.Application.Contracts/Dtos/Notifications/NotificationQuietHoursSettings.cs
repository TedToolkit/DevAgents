// -----------------------------------------------------------------------
// <copyright file="NotificationQuietHoursSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Configures quiet hours during which instant outbound notifications are suppressed.</summary>
public sealed record NotificationQuietHoursSettings(
    bool Enabled = false,
    int StartHour = 22,
    int StartMinute = 0,
    int EndHour = 8,
    int EndMinute = 0,
    bool RollIntoNextDigest = true);