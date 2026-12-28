// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Event payload published when notification settings or delivery status changes.</summary>
public sealed class NotificationSettingsChangedEventArgs(NotificationSettingsState state) : EventArgs
{
    public NotificationSettingsState State { get; } = state;
}