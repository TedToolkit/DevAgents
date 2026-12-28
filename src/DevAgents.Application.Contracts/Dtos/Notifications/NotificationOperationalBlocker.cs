// -----------------------------------------------------------------------
// <copyright file="NotificationOperationalBlocker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Represents a host-level operational blocker (e.g., expired connection or quota pause) eligible for notification.</summary>
public sealed record NotificationOperationalBlocker(
    string Key,
    string ProjectName,
    Guid ProjectStateId,
    string Title,
    string Detail,
    Uri? ProviderUrl = null);