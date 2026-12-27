// -----------------------------------------------------------------------
// <copyright file="DiagnosticSnapshotRunReference.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Diagnostics;

public sealed record DiagnosticSnapshotRunReference(
    string DiagnosticRunId,
    DateTimeOffset StartedAt,
    long DurationMs,
    string? Source,
    string? Stage,
    string? Role,
    string? Runtime,
    string? ModelId,
    string Status,
    string RelativePath,
    long? TotalTokens);