// -----------------------------------------------------------------------
// <copyright file="INotificationSettingsStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

public interface INotificationSettingsStore
{
    NotificationSettings Read();

    void Write(NotificationSettings settings);
}