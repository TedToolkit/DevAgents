// -----------------------------------------------------------------------
// <copyright file="BranchAuditCandidateResponse.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Agents.Chat;

internal sealed class BranchAuditCandidateResponse
{
    public string? Key { get; set; }

    public string? Category { get; set; }

    public string? Severity { get; set; }

    public string? Title { get; set; }

    public string? Problem { get; set; }

    public IReadOnlyList<string>? Evidence { get; set; }

    public string? ProposedScope { get; set; }

    public int? ExistingIssueNumber { get; set; }

    public bool Recommended { get; set; } = true;
}