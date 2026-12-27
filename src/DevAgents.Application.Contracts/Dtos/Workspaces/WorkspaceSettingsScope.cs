// -----------------------------------------------------------------------
// <copyright file="WorkspaceSettingsScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceSettingsScope(string? WorkspacePath, RepositoryPlatform? Provider = null,
    string? Server = null, string? NamespacePath = null, Guid? ProjectStateId = null, RepositoryIdentity? ProjectIdentity = null);