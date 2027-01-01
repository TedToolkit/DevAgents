// -----------------------------------------------------------------------
// <copyright file="IDiagnosticSnapshotStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Diagnostics;

public interface IDiagnosticSnapshotStore
{
    string DiagnosticsDirectory { get; }

    string ApplicationVersion { get; }

    DiagnosticSnapshotResult WriteSnapshot(DiagnosticSnapshotWriteRequest request);
}