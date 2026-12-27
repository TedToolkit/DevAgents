// -----------------------------------------------------------------------
// <copyright file="NavigationLinks.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;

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

    public static async Task OpenExternalUrlAsync(Control anchor, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        await OpenExternalUriAsync(anchor, uri).ConfigureAwait(true);
    }

    public static async Task OpenExternalUriAsync(Control anchor, Uri? uri)
    {
        if (uri is null || TopLevel.GetTopLevel(anchor) is not { } top)
        {
            return;
        }

        try
        {
            await top.Launcher.LaunchUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // Ignore launcher unavailability; the visible link remains accessible.
        }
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