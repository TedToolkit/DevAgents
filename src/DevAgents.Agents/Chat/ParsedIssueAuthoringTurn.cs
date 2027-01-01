// -----------------------------------------------------------------------
// <copyright file="ParsedIssueAuthoringTurn.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Chat;

public sealed record ParsedIssueAuthoringTurn(
    bool ShouldClarify,
    string Reply,
    IReadOnlyList<ChatQuestion>? Questions,
    ParsedIssueDraft? Draft);