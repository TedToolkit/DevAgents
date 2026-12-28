// -----------------------------------------------------------------------
// <copyright file="ParsedBranchAuditDraft.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

public sealed record ParsedBranchAuditDraft(
    string Key,
    string Title,
    string Body,
    int? ExistingIssueNumber);