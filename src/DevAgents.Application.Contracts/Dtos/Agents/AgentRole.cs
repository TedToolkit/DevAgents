// -----------------------------------------------------------------------
// <copyright file="AgentRole.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public enum AgentRole
{
    Default = 0,

    Prepare = 1,

    Validation = 2,

    Planning = 3,

    TestEngineer = 4,

    Developer = 5,

    Reviewer = 6,

    Delivery = 7,

    IssueAuthor = 8,

    Chat = 9,
}