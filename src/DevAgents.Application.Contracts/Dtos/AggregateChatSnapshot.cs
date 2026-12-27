// -----------------------------------------------------------------------
// <copyright file="AggregateChatSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record AggregateChatSnapshot(AggregateChatScope Scope, IReadOnlyList<ChatMessage> Messages,
    IReadOnlyList<ChatDecision> Pending, bool InteractiveBusy);