// -----------------------------------------------------------------------
// <copyright file="IAgentActivityStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Activity;

/// <summary>Persists the bounded installation-local Agent activity broadcast log.</summary>
public interface IAgentActivityStore
{
    IReadOnlyList<AgentActivityMessage> Read();

    void Write(IReadOnlyList<AgentActivityMessage> messages);
}