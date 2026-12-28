// -----------------------------------------------------------------------
// <copyright file="NotificationPrivacyLevel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Controls how much repository and task detail is included in outbound notifications.</summary>
public enum NotificationPrivacyLevel
{
    Standard = 0,

    Minimal = 1,
}