// -----------------------------------------------------------------------
// <copyright file="ProjectRegistration.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ProjectRegistration(RepositoryIdentity Identity, Guid ConnectionId, long LastKnownOwnerId,
    string LastKnownFullName, string LastKnownDefaultBranch, string CheckoutPath, string RemoteName, string? TargetBranchOverride,
    IssueIntakeRule Intake, int IssueSyncIntervalSeconds, long? ConnectionAccountId = null)
{
    public const int DEFAULT_ISSUE_SYNC_INTERVAL_SECONDS = 300;

    public Guid ProjectStateId { get; init; }
}