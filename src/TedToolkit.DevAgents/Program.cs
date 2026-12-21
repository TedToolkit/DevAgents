// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application.EntryPoints;
using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var provider = DevAgentsComposition.CreateDefault();
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetName().Version);
            return 0;
        }

        return CommandLineApplication.CanHandle(args)
            ? provider.GetRequiredService<CommandLineApplication>().RunAsync(args, Console.Out, Console.Error, CancellationToken.None)
                .GetAwaiter().GetResult()
            : DesktopLauncher.Run(provider, args);
    }
}