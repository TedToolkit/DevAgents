// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryArtifactCleanupReason.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskDeliveryArtifactCleanupReason
{
    Reviewed = 0,

    Expired = 1,

    QuotaExceeded = 2,

    Manual = 3,

    Replaced = 4,
}