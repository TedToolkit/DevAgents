// -----------------------------------------------------------------------
// <copyright file="IAiRunDiagnosticStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Diagnostics;

public interface IAiRunDiagnosticStore
{
    string RunsDirectory { get; }

    void Write(AiRunDiagnosticRecord record);

    IReadOnlyList<StoredAiRunDiagnostic> ReadRecent(Guid? projectStateId, int? objectId, int maxCount);
}