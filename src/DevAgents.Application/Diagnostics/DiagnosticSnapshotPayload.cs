// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotPayload.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Diagnostics;

public sealed record DiagnosticSnapshotPayload(
    int SchemaVersion,
    string SnapshotId,
    DateTimeOffset CapturedAt,
    string ApplicationVersion,
    string OperatingSystem,
    DiagnosticFeedbackCategory Category,
    string? UserNote,
    DiagnosticUiContext UiContext,
    int IncludedLogLines,
    IReadOnlyList<DiagnosticSnapshotRunReference> RecentRuns,
    IReadOnlyList<string> LinkedStateFiles,
    IReadOnlyList<string> RecentActivities);