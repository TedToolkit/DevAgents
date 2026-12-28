// -----------------------------------------------------------------------
// <copyright file="INotificationService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

/// <summary>Manages local-first notification settings, test delivery, digests, and window-focus suppression.</summary>
public interface INotificationService
{
    event EventHandler<NotificationSettingsChangedEventArgs>? Changed;

    NotificationSettingsState State { get; }

    Task<NotificationSettingsState> UpdateSettingsAsync(
        NotificationSettings settings,
        string? newSecret = null,
        bool clearSecret = false,
        CancellationToken cancellationToken = default);

    Task<NotificationSettingsState> SetProjectOverrideAsync(
        Guid projectStateId,
        NotificationProjectOverrideMode mode,
        CancellationToken cancellationToken = default);

    Task<NotificationTestResult> SendTestEmailAsync(
        NotificationSettings? draftSettings = null,
        string? draftSecret = null,
        CancellationToken cancellationToken = default);

    Task<NotificationTestResult> SendDigestNowAsync(CancellationToken cancellationToken = default);

    void SetWindowFocused(bool isFocused);

    Task NotifyOperationalBlockerAsync(
        NotificationOperationalBlocker blocker,
        CancellationToken cancellationToken = default);
}