// -----------------------------------------------------------------------
// <copyright file="BranchAuditCandidate.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record BranchAuditCandidate(
    string Key,
    BranchAuditCategory Category,
    BranchAuditSeverity Severity,
    string Title,
    string Problem,
    IReadOnlyList<string> Evidence,
    string ProposedScope,
    int? ExistingIssueNumber = null,
    bool Recommended = true);