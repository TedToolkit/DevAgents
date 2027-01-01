// -----------------------------------------------------------------------
// <copyright file="BulkOperation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum BulkOperation
{
    IssuePrepareOnly = 0,

    IssuePrepareAndQueue = 1,

    TaskStartOrQueue = 2,

    TaskPause = 3,

    TaskValidate = 4,

    TaskCancel = 5,

    ReviewStart = 6,

    ReviewPause = 7,

    ReviewSyncSnapshot = 8,

    ReviewCancel = 9,
}