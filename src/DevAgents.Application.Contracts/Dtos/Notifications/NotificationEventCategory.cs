// -----------------------------------------------------------------------
// <copyright file="NotificationEventCategory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Bitmask of notification event categories a maintainer can subscribe to.</summary>
[Flags]
public enum NotificationEventCategory
{
    None = 0,

    ActionRequired = 1 << 0,

    TaskFailed = 1 << 1,

    TaskCompleted = 1 << 2,

    OperationalBlocker = 1 << 3,

    Informational = 1 << 4,

    Default = ActionRequired | TaskFailed | TaskCompleted | OperationalBlocker,
}