// -----------------------------------------------------------------------
// <copyright file="DiagnosticUiContext.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record DiagnosticUiContext(
    string? WorkspaceRoot = null,
    string? WorkspaceTitle = null,
    string? ProjectName = null,
    string? ProjectRepositoryPath = null,
    Guid? ProjectStateId = null,
    string? ActiveSurface = null,
    string? ActiveSubTab = null,
    string? ObjectKind = null,
    int? ObjectId = null,
    string? ObjectReference = null,
    string? ObjectTitle = null,
    string? BreadcrumbPath = null,
    bool IsChatOpen = false,
    string? ChatScopeTitle = null,
    string? ActiveStatusText = null,
    string? RuntimeSummary = null);