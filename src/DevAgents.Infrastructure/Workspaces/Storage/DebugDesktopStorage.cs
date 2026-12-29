// -----------------------------------------------------------------------
// <copyright file="DebugDesktopStorage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using DevAgents.Application.Chat;
using DevAgents.Application.Connections;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Connections;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Infrastructure.Workspaces;

public static class DebugDesktopStorage
{
    public static void AddDebugDesktopStorage(this IServiceCollection services, string root)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IWorkspaceHistoryStore>(_ => new WorkspaceHistoryStore(Path.Combine(root, "recent-workspaces.json")));
        services.AddSingleton<IConnectionCatalogStore>(_ => new ConnectionCatalogStore(Path.Combine(root, "connections.json")));
        services.AddSingleton<IWorkspaceCacheStore>(_ => new WorkspaceCacheStore(Path.Combine(root, "workspace-cache")));
        services.AddSingleton<IChatProjectStore>(_ => new ChatProjectStore(Path.Combine(root, "chat")));
        services.AddSingleton(_ => new ProjectRelinkReceiptStore(Path.Combine(root, "relinks")));
    }
}
#endif