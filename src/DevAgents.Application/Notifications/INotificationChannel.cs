// -----------------------------------------------------------------------
// <copyright file="INotificationChannel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

public interface INotificationChannel
{
    NotificationChannelKind Kind { get; }

    Task<NotificationChannelSendResult> SendAsync(
        NotificationDispatchItem item,
        NotificationSettings settings,
        string? secret,
        CancellationToken cancellationToken);
}