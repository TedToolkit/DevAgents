// -----------------------------------------------------------------------
// <copyright file="ChatReplyQuestionResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed record ChatReplyQuestionResponse(
    string? Id,
    string? Prompt,
    bool AllowMultiple,
    IReadOnlyList<ChatReplyOptionResponse>? Options);