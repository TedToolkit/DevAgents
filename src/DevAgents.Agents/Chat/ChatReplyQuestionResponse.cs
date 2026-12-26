// -----------------------------------------------------------------------
// <copyright file="ChatReplyQuestionResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed record ChatReplyQuestionResponse(
    string? Id,
    string? Prompt,
    bool AllowMultiple,
    IReadOnlyList<ChatReplyOptionResponse>? Options);