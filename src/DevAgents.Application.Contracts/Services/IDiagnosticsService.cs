// -----------------------------------------------------------------------
// <copyright file="IDiagnosticsService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IDiagnosticsService
{
    string LogsDirectory { get; }

    string DiagnosticsDirectory { get; }

    Task<DiagnosticSnapshotResult> CaptureSnapshotAsync(
        DiagnosticSnapshotRequest request,
        CancellationToken cancellationToken);
}