// -----------------------------------------------------------------------
// <copyright file="WorkspaceWelcomeView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Views;

internal sealed partial class WorkspaceWelcomeView : UserControl
{
    public WorkspaceWelcomeView()
    {
        InitializeComponent();
    }

    internal static async Task OpenFolderAsync(TopLevel? top, WorkspaceBrowserViewModel model)
    {
        if (top?.StorageProvider is not { CanPickFolder: true, } storage)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions()
        {
            Title = Localization.Welcome.OpenWorkspaceFolder,
            AllowMultiple = false,
        }).ConfigureAwait(true);
        if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        await model.OpenFolderAsync(path).ConfigureAwait(true);
    }

    private async void OpenFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        await OpenFolderAsync(TopLevel.GetTopLevel(this), model).ConfigureAwait(true);
    }

    private async void OpenRecent(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || RecentList.SelectedItem is not RecentWorkspace recent)
        {
            return;
        }

        await model.OpenFolderAsync(recent.Path).ConfigureAwait(true);
    }

    private async void RevealRecent(object? sender, RoutedEventArgs args)
    {
        if (sender is not MenuItem { DataContext: RecentWorkspace recent, } || !Directory.Exists(recent.Path)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(recent.Path)).ConfigureAwait(true);
    }

    private async void ForgetRecent(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not MenuItem { DataContext: RecentWorkspace recent, })
        {
            return;
        }

        await model.ForgetRecentCommand.ExecuteAsync(recent).ConfigureAwait(true);
    }
}