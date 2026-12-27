// -----------------------------------------------------------------------
// <copyright file="AgentActivityRole.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Identifies the Agent or system role speaking in an activity broadcast.</summary>
public enum AgentActivityRole
{
    System = 0,

    Coordinator = 1,

    Architect = 2,

    Planner = 3,

    Implementer = 4,

    Reviewer = 5,

    Discovery = 6,
}