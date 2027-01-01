// -----------------------------------------------------------------------
// <copyright file="ProjectContextRole.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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

    IssueAuthor = 8,
}