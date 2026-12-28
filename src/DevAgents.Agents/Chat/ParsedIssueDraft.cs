// -----------------------------------------------------------------------
// <copyright file="ParsedIssueDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

public sealed record ParsedIssueDraft(
    string Key,
    string Title,
    string Body,
    int? ExistingIssueNumber,
    IReadOnlyList<string>? Labels = null,
    string? Milestone = null);