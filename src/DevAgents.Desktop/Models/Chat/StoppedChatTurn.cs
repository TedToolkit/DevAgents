// -----------------------------------------------------------------------
// <copyright file="StoppedChatTurn.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record StoppedChatTurn(string PromptText, ChatIntent Intent, ChatDecision? RevisionTarget, DateTimeOffset StoppedAt,
    ChatModeId? ModeId = null);