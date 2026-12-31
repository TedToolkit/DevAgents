// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Services;
using DevAgents.ImGui;
#if DEBUG
using DevAgents.Infrastructure.Workspaces;
#endif

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetName().Version);
            return 0;
        }

        using var services = DevAgentsComposition.CreateDesktop();
#if DEBUG
        var capture = args is ["--check", var path,] ? Path.GetFullPath(path) : null;
        if (capture is not null)
        {
            var session = services.GetRequiredService<Samples.SampleWorkspace>().Session;
            var root = Path.Combine(session.FullName, "empty");
            using var empty = DevAgentsComposition.CreateDefault(root, collection => collection.AddDebugDesktopStorage(root));
            ImGuiDesktop.Run(empty, capture: capture);
            if (services.GetRequiredService<IWorkspaceService>().State.Root is null)
            {
                throw new InvalidOperationException("Expected an open sample workspace.");
            }
        }

        ImGuiDesktop.Run(services, capture: capture);
#else
        using var lease = services.GetRequiredService<ISingleInstanceCoordinator>().TryAcquireOrActivate();
        if (lease.IsPrimary)
        {
            ImGuiDesktop.Run(services, lease);
        }
#endif
        return 0;
    }
}