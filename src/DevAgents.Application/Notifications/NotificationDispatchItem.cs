// -----------------------------------------------------------------------
// <copyright file="NotificationDispatchItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Notifications;

public sealed record NotificationDispatchItem(
    Guid Id,
    NotificationDispatchKind Kind,
    string Subject,
    string PlainTextBody,
    string HtmlBody,
    NotificationThreadHeaders? ThreadHeaders,
    DateTimeOffset CreatedAtUtc);