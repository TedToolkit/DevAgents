// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryDiffFileStatus.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskDeliveryDiffFileStatus
{
    Modified = 0,

    Added = 1,

    Deleted = 2,

    Renamed = 3,

    Copied = 4,

    Binary = 5,
}