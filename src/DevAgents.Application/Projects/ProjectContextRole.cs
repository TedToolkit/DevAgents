// -----------------------------------------------------------------------
// <copyright file="ProjectContextRole.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Projects;

public enum ProjectContextRole
{
    Chat = 0,

    IssueAnalyst = 1,

    Planner = 2,

    Architect = 3,

    Developer = 4,

    TestEngineer = 5,

    Reviewer = 6,

    Delivery = 7,
}