// -----------------------------------------------------------------------
// <copyright file="NotificationThreadHeaders.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Notifications;

public sealed record NotificationThreadHeaders(
    string MessageId,
    string? InReplyTo,
    IReadOnlyList<string> References);