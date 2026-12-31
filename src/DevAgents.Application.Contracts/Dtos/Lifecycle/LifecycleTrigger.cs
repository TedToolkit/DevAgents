// -----------------------------------------------------------------------
// <copyright file="LifecycleTrigger.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum LifecycleTrigger
{
    Block = 0,

    Cancel = 1,

    Clarify = 2,

    Complete = 3,

    ConfirmPublication = 4,

    Defer = 5,

    Deliver = 6,

    Dispatch = 7,

    Fail = 8,

    FinishReview = 9,

    Pause = 10,

    Publish = 11,

    ReReview = 12,

    RequestInput = 13,

    Resume = 14,

    Retry = 15,

    Rework = 16,

    Start = 17,

    SupplyInput = 18,

    Unblock = 19,

    Validate = 20,

    ValidateAndStart = 21,
}