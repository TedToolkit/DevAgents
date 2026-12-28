// -----------------------------------------------------------------------
// <copyright file="NotificationDigestFrequency.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Specifies how often scheduled activity digests are sent.</summary>
public enum NotificationDigestFrequency
{
    Off = 0,

    Daily = 1,

    Weekly = 2,
}