// -----------------------------------------------------------------------
// <copyright file="IWorkspaceHistoryStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Workspaces;

public interface IWorkspaceHistoryStore
{
    Task<IReadOnlyList<RecentWorkspace>> ReadAsync(CancellationToken cancellationToken);

    Task RememberAsync(string path, CancellationToken cancellationToken);

    Task RenameAsync(string path, string name, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, WorkspaceScopeOverrides>> ReadScopeOverridesAsync(CancellationToken cancellationToken);

    Task SaveScopeOverridesAsync(string key, WorkspaceScopeOverrides settings, CancellationToken cancellationToken);

    Task ForgetAsync(string path, CancellationToken cancellationToken);
}