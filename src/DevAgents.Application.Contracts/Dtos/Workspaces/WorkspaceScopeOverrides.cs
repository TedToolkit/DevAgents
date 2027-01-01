// -----------------------------------------------------------------------
// <copyright file="WorkspaceScopeOverrides.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceScopeOverrides(
    int? IssueSyncIntervalSeconds = null,
    Guid? ConnectionId = null,
    long? ConnectionAccountId = null,
    string? DefaultIssueQuery = null,
    TaskDeliveryMode? DefaultDeliveryMode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AppearanceLanguage? OutputLanguage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<AgentRoleAssignment>? AgentAssignments = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DeleteRemoteBranchAfterMerge = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeliveryDetailLevel? DefaultDeliveryDetailLevel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DeliveryArtifactRetentionHours = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DeliveryReviewCleanupAction? DeliveryReviewCleanupAction = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DeliveryArtifactQuotaMegabytes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DefaultReviewQuery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? RequireDeliveryApproval = null)
{
    public const string DEFAULT_ISSUE_QUERY = "assignee:@me ";

    public const string DEFAULT_REVIEW_QUERY = "reviewer:@me ";

    public const TaskDeliveryMode DEFAULT_DELIVERY_MODE = TaskDeliveryMode.PullRequest;

    public const AppearanceLanguage DEFAULT_OUTPUT_LANGUAGE = AppearanceLanguage.System;

    public const bool DEFAULT_DELETE_REMOTE_BRANCH_AFTER_MERGE = true;

    public const DeliveryDetailLevel DEFAULT_DELIVERY_DETAIL_LEVEL = Dtos.DeliveryDetailLevel.Summary;

    public const int DEFAULT_DELIVERY_ARTIFACT_RETENTION_HOURS = 24;

    public const DeliveryReviewCleanupAction DEFAULT_DELIVERY_REVIEW_CLEANUP_ACTION =
        Dtos.DeliveryReviewCleanupAction.CleanImmediately;

    public const int DEFAULT_DELIVERY_ARTIFACT_QUOTA_MEGABYTES = 2048;
}