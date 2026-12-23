// -----------------------------------------------------------------------
// <copyright file="NavigationLinks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace DevAgents.Desktop.Views;

internal static class NavigationLinks
{
    public static Task OpenRepositoryAsync(Control anchor, Uri? repository)
    {
        return repository is not null && TopLevel.GetTopLevel(anchor) is { } top
            ? top.Launcher.LaunchUriAsync(repository) : Task.CompletedTask;
    }

    public static async Task OpenFolderAsync(Control anchor, string? directory)
    {
        if (directory is null || TopLevel.GetTopLevel(anchor) is not { } top
            || !await Task.Run(() => Directory.Exists(directory)).ConfigureAwait(true))
        {
            return;
        }

        await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory)).ConfigureAwait(true);
    }
}