// -----------------------------------------------------------------------
// <copyright file="DeliveryReviewCleanupAction.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum DeliveryReviewCleanupAction
{
    CleanImmediately = 0,

    CleanAfterDelay = 1,

    MarkOnly = 2,
}