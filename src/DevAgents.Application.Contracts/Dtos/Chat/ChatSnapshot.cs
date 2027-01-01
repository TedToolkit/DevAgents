// -----------------------------------------------------------------------
// <copyright file="ChatSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ChatSnapshot(ChatContext Context, IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatDecision> Decisions,
    IReadOnlyList<ChatDecision> Pending, bool InteractiveBusy);