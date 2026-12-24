// -----------------------------------------------------------------------
// <copyright file="ApplicationUpdaterFactory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Updates;

using TedToolkit.DependencyInjection;

using Velopack.Locators;

namespace DevAgents.Infrastructure.Updates;

internal static class ApplicationUpdaterFactory
{
    [Singleton<IApplicationUpdater>]
    public static IApplicationUpdater Create(IReleaseFeedClient feedClient)
    {
        ArgumentNullException.ThrowIfNull(feedClient);

        if (OperatingSystem.IsWindows())
        {
            if (WindowsInstallationHooks.IsInstalled
                && VelopackLocator.IsCurrentSet
                && VelopackLocator.Current.CurrentlyInstalledVersion is not null)
            {
                return new VelopackApplicationUpdater(VelopackLocator.Current, feedClient);
            }

            return new PassiveApplicationUpdater(
                AppContext.BaseDirectory,
                "Running from a non-installed or development build. Install the Windows release to enable automatic updates.");
        }

        return new PassiveApplicationUpdater(
            AppContext.BaseDirectory,
            "Automatic in-app updates are available on installed Windows builds. Download the latest release from GitHub Releases.");
    }
}