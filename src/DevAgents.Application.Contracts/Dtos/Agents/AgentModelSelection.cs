// -----------------------------------------------------------------------
// <copyright file="AgentModelSelection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AgentModelSelection(
    Guid? ProfileId = null,
    RuntimeKind? Runtime = null,
    string? ModelId = null,
    string? ReasoningEffort = null);