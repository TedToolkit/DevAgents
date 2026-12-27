// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotResult.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record DiagnosticSnapshotResult(
    string SnapshotId,
    DateTimeOffset CapturedAt,
    string BundleDirectory,
    string SummaryMarkdownPath,
    string SnapshotJsonPath,
    string PromptSnippet,
    int IncludedLogLines,
    int IncludedAiRunCount,
    IReadOnlyList<string> LinkedStateFiles);