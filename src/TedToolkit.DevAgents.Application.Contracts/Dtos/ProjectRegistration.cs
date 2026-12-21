// -----------------------------------------------------------------------
// <copyright file="ProjectRegistration.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record ProjectRegistration(RepositoryIdentity Identity, Guid ConnectionId, long LastKnownOwnerId,
    string LastKnownFullName, string LastKnownDefaultBranch, string CheckoutPath, string RemoteName, string? TargetBranchOverride,
    IssueIntakeRule Intake, int IssueSyncIntervalSeconds)
{
    public Guid ProjectStateId { get; init; }

    public long? ExpectedAccountId { get; init; }
}