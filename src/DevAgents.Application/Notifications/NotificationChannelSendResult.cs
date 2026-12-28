// -----------------------------------------------------------------------
// <copyright file="NotificationChannelSendResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Notifications;

public sealed record NotificationChannelSendResult(
    bool Succeeded,
    string Message,
    string? DiagnosticDetail = null,
    bool IsTransientFailure = false);