// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Observed notification settings, credential presence, delivery health, and persistence error state.</summary>
public sealed record NotificationSettingsState(
    NotificationSettings Settings,
    bool HasStoredCredential,
    NotificationDeliveryStatus? LastEmailDelivery = null,
    string? Error = null);