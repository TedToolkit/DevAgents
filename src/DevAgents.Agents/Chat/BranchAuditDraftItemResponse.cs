// -----------------------------------------------------------------------
// <copyright file="BranchAuditDraftItemResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed class BranchAuditDraftItemResponse
{
    public string? Key { get; set; }

    public string? Title { get; set; }

    public string? Body { get; set; }

    public int? ExistingIssueNumber { get; set; }
}