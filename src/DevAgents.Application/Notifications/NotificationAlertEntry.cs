// -----------------------------------------------------------------------
// <copyright file="NotificationAlertEntry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Notifications;

internal sealed record NotificationAlertEntry(
    NotificationEventCategory Category,
    string ProjectName,
    Guid ProjectStateId,
    string ObjectReference,
    string Title,
    string Detail,
    DateTimeOffset TimestampUtc,
    ProjectObjectKind? ObjectKind = null,
    int? ObjectId = null,
    string? ReplacementKey = null,
    Uri? ProviderUrl = null);