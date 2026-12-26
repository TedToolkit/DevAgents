// -----------------------------------------------------------------------
// <copyright file="AgentActivityAttention.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Indicates whether an Agent activity broadcast requires maintainer action or has been resolved.</summary>
public enum AgentActivityAttention
{
    Informational = 0,

    ActionRequired = 1,

    Resolved = 2,

    Superseded = 3,
}