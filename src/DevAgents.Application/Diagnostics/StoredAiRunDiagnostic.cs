// -----------------------------------------------------------------------
// <copyright file="StoredAiRunDiagnostic.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Diagnostics;

public sealed record StoredAiRunDiagnostic(
    string FilePath,
    AiRunDiagnosticRecord Record);