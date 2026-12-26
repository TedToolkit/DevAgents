// -----------------------------------------------------------------------
// <copyright file="IssueIndexDocument.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Issues;

internal sealed record IssueIndexDocument(int SchemaVersion, Guid ProjectStateId, RepositoryIdentity Project, long Revision,
    int LastIssueId, int LastReviewId, IReadOnlyList<int> IssueIds, IReadOnlyList<int> ReviewIds)
{
    internal const int CURRENT_SCHEMA_VERSION = 2;
}