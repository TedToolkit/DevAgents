// -----------------------------------------------------------------------
// <copyright file="DebugDesktopStorage.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using DevAgents.Application.Chat;
using DevAgents.Application.Connections;
using DevAgents.Application.Tasks;
using DevAgents.Application.Workspaces;
using DevAgents.Infrastructure.Chat;
using DevAgents.Infrastructure.Connections;
using DevAgents.Infrastructure.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevAgents.Infrastructure.Workspaces;

public static class DebugDesktopStorage
{
    public static void AddDebugDesktopStorage(this IServiceCollection services, string root)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Collection lookups must only see session-scoped stores and local Git operations.
        services.RemoveAll<IWorkspaceHistoryStore>();
        services.RemoveAll<IConnectionCatalogStore>();
        services.RemoveAll<IWorkspaceCacheStore>();
        services.RemoveAll<IChatProjectStore>();
        services.RemoveAll<ITaskRepository>();
        services.RemoveAll<ITaskWorktreeManager>();
        services.RemoveAll<ProjectRelinkReceiptStore>();
        services.AddSingleton<IWorkspaceHistoryStore>(_ => new WorkspaceHistoryStore(Path.Combine(root, "recent-workspaces.json")));
        services.AddSingleton<IConnectionCatalogStore>(_ => new ConnectionCatalogStore(Path.Combine(root, "connections.json")));
        services.AddSingleton<IWorkspaceCacheStore>(_ => new WorkspaceCacheStore(Path.Combine(root, "workspace-cache")));
        services.AddSingleton<IChatProjectStore>(_ => new ChatProjectStore(Path.Combine(root, "chat")));
        services.AddSingleton<ITaskRepository>(_ => new FileTaskRepository(Path.Combine(root, "tasks")));
        services.AddSingleton<ITaskWorktreeManager>(_ => new GitTaskWorktreeManager() { LocalOnly = true, });
        services.AddSingleton(_ => new ProjectRelinkReceiptStore(Path.Combine(root, "relinks")));
    }

    public static void SetTrial(ITaskDeliveryArtifactStore artifacts, string checkout, int id)
    {
        if (artifacts is not FileTaskDeliveryArtifactStore store)
        {
            return;
        }

        store.SampleTrial = (checkout, id);
    }

    public static async Task InitializeCheckoutAsync(string checkout, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkout);
        if (Directory.Exists(checkout))
        {
            throw new InvalidOperationException("A sample checkout must start in a new directory.");
        }

        string[] redirects = ["GIT_DIR", "GIT_COMMON_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY",];
        if (redirects.Any(key => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key))))
        {
            throw new InvalidOperationException("Clear Git repository overrides before opening a sample workspace.");
        }

        Directory.CreateDirectory(checkout);
        await GitAsync(["init", "--quiet", "--template=", "--initial-branch=main",]).ConfigureAwait(false);
        var config = Path.Combine(checkout, ".git", "config");
        await File.AppendAllTextAsync(config,
            "\n[protocol]\n allow = never\n[core]\n hooksPath = .git/disabled-hooks\n[commit]\n gpgSign = false\n",
            cancellationToken).ConfigureAwait(false);
        var template = Path.Combine(AppContext.BaseDirectory, "samples", "workspace");
        foreach (var file in Directory.EnumerateFiles(template, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(checkout, Path.GetRelativePath(template, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }

        await GitAsync(["add", "--", ".",]).ConfigureAwait(false);
        await GitAsync(["commit", "--quiet", "-m", "Initialize local sample project",]).ConfigureAwait(false);

        async Task GitAsync(string[] arguments)
        {
            var result = await GitWorktreeUtilities.RunGitAsync(checkout, arguments, cancellationToken).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                return;
            }

            throw new InvalidOperationException($"Cannot initialize the sample checkout. {result.Stderr}");
        }
    }
}
#endif