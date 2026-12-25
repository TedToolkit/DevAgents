// -----------------------------------------------------------------------
// <copyright file="AgentActivityStateChangedEventArgs.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

/// <summary>Event arguments raised when the Agent activity broadcast feed changes.</summary>
/// <param name="state"></param>
public sealed class AgentActivityStateChangedEventArgs(AgentActivityState state) : EventArgs
{
    public AgentActivityState State { get; } = state;
}