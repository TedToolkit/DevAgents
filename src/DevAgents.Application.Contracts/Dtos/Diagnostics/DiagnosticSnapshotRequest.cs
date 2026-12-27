// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotRequest.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record DiagnosticSnapshotRequest(
    DiagnosticUiContext UiContext,
    DiagnosticFeedbackCategory Category = DiagnosticFeedbackCategory.Bug,
    string? UserNote = null,
    int RecentLogWindowMinutes = 15,
    int MaxRecentRuns = 5);