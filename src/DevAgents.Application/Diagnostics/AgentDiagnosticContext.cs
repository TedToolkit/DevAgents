// -----------------------------------------------------------------------
// <copyright file="AgentDiagnosticContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Diagnostics;

public sealed record AgentDiagnosticContext(
    string? Source = null,
    string? ProjectName = null,
    Guid? ProjectStateId = null,
    string? ObjectKind = null,
    int? ObjectId = null,
    string? Stage = null,
    string? Role = null);