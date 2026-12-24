// -----------------------------------------------------------------------
// <copyright file="WindowsInstallationHooks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Velopack;

namespace DevAgents.Infrastructure.Updates;

/// <summary>Runs Velopack's startup lifecycle hooks for installed Windows builds.</summary>
public static class WindowsInstallationHooks
{
    public static bool IsInstalled
    {
        get
        {
            return OperatingSystem.IsWindows()
                && File.Exists(Path.Combine(AppContext.BaseDirectory, "sq.version"));
        }
    }

    public static void RunStartupHooks(string[] args)
    {
        if (!IsInstalled)
        {
            return;
        }

        VelopackApp.Build()
            .SetArgs(args)
            .SetAutoApplyOnStartup(false)
            .Run();
    }
}