// -----------------------------------------------------------------------
// <copyright file="NotificationProjectOverrideMode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Controls per-project notification filtering relative to global settings.</summary>
public enum NotificationProjectOverrideMode
{
    Inherit = 0,

    Muted = 1,

    ActionRequiredOnly = 2,
}