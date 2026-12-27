// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotWriteRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Diagnostics;

public sealed record DiagnosticSnapshotWriteRequest(
    string SnapshotId,
    DateTimeOffset CapturedAt,
    DiagnosticFeedbackCategory Category,
    string? UserNote,
    DiagnosticUiContext UiContext,
    IReadOnlyList<string> LogLines,
    IReadOnlyList<StoredAiRunDiagnostic> RecentRuns,
    IReadOnlyList<string> LinkedStateFiles,
    IReadOnlyList<string> RecentActivities,
    string SummaryMarkdown,
    string PromptSnippet);