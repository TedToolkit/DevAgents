// -----------------------------------------------------------------------
// <copyright file="ActiveChatSessionSummary.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Summarizes an active project, issue, task, or preparation Chat session.</summary>
/// <param name="Context"></param>
/// <param name="ProjectName"></param>
/// <param name="LastMessageAt"></param>
/// <param name="LastAuthor"></param>
/// <param name="LastPreview"></param>
/// <param name="MessageCount"></param>
/// <param name="PendingDecisionCount"></param>
public sealed record ActiveChatSessionSummary(
    ChatContext Context,
    string ProjectName,
    DateTimeOffset LastMessageAt,
    string LastAuthor,
    string LastPreview,
    int MessageCount,
    int PendingDecisionCount);