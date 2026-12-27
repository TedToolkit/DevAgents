// -----------------------------------------------------------------------
// <copyright file="AgentActivityState.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Current snapshot of the Agent activity broadcast feed and any persistence diagnostic.</summary>
/// <param name="Messages"></param>
/// <param name="Error"></param>
public sealed record AgentActivityState(IReadOnlyList<AgentActivityMessage> Messages, string? Error = null);