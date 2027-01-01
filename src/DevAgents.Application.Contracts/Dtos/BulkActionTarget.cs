// -----------------------------------------------------------------------
// <copyright file="BulkActionTarget.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record BulkActionTarget(
    BulkTargetKind Kind,
    RepositoryIdentity Project,
    long Number,
    TaskDisplayStatus? TaskStatus = null,
    ReviewExecutionStatus? ReviewStatus = null,
    string? DefaultBranch = null,
    string? TargetBranch = null,
    bool HasConfirmationItems = false,
    bool HasCancelledPrerequisites = false,
    Guid? ProjectStateId = null,
    long? EntityId = null,
    NativeIssue? Issue = null,
    string? WorkspaceRoot = null,
    NativePullRequest? PullRequest = null,
    string? IssueRevision = null,
    IssueSyncState SyncState = IssueSyncState.Fresh,
    bool IsStartupPreview = false,
    bool IsPreparing = false,
    bool HasTaskCoverage = false,
    bool IsSample = false,
    bool IsAggregate = false,
    TaskPreparationGranularity Granularity = TaskPreparationGranularity.Auto);