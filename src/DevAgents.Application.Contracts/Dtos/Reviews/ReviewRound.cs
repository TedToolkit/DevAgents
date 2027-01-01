// -----------------------------------------------------------------------
// <copyright file="ReviewRound.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

public sealed record ReviewRound(
    int RoundNumber,
    string BaseSha,
    string HeadSha,
    ReviewRoundStage Stage,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string AiSummary,
    string TriageSummary,
    ReviewVerdict SelectedVerdict,
    IReadOnlyList<ReviewFinding> Findings,
    IReadOnlyList<ReviewThreadEvaluation> ThreadEvaluations,
    IReadOnlyList<ReviewNativeThread> ThreadsSnapshot,
    IReadOnlyList<TaskDeliveryDiffFileEntry> FilesSummary,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartSha = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReviewPublicationReceipt? Receipt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Diagnostic = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AgentRunId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AgentSessionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WorktreePath = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CheckedOutSha = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? MissingItems = null);