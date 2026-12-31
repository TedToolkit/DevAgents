// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Services;
using DevAgents.ImGui;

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
        ImGuiDesktop.Run(services, capture: args is ["--check", var path,] ? Path.GetFullPath(path) : null);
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