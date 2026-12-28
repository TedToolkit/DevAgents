// -----------------------------------------------------------------------
// <copyright file="NotificationDeliveryStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Records the most recent delivery attempt outcome for a notification channel.</summary>
public sealed record NotificationDeliveryStatus(
    DateTimeOffset? LastAttemptAtUtc,
    DateTimeOffset? LastSuccessAtUtc,
    bool Succeeded,
    string? LastError = null);