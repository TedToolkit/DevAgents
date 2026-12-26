// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowStageKind.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum TaskWorkflowStageKind
{
    Planning = 0,

    AcceptanceTest = 1,

    Test = 2,

    Implementation = 3,

    Refactoring = 4,

    Verification = 5,

    Review = 6,

    IssueCoordination = 7,

    Delivery = 8,

    Validation = 9,
}