// -----------------------------------------------------------------------
// <copyright file="ChatSnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ChatSnapshot(ChatContext Context, IReadOnlyList<ChatMessage> Messages, IReadOnlyList<ChatDecision> Decisions,
    IReadOnlyList<ChatDecision> Pending, bool InteractiveBusy);