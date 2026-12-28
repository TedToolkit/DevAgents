// -----------------------------------------------------------------------
// <copyright file="ActiveChatSessionSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Summarizes an active project, issue, task, or preparation Chat session.</summary>
public sealed record ActiveChatSessionSummary(
    ChatContext Context,
    string ProjectName,
    DateTimeOffset LastMessageAt,
    string LastAuthor,
    string LastPreview,
    int MessageCount,
    int PendingDecisionCount);