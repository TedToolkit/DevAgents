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

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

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

        await model.OpenFolderAsync(path, false).ConfigureAwait(true);
    }

    private async void OpenFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        await OpenFolderAsync(TopLevel.GetTopLevel(this), model).ConfigureAwait(true);
    }

    private async void OpenRecent(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: RecentWorkspace recent, })
        {
            return;
        }

        await model.OpenFolderAsync(recent.Path, false).ConfigureAwait(true);
    }

    private void WorkspaceActionsRequested(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Control { DataContext: RecentWorkspace recent, } anchor
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        args.Handled = true;
        NavigationPopups.ShowWorkspaceActions(owner, anchor, model, recent);
    }

    internal static async Task RenameWorkspaceAsync(Window owner, WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        var name = await WorkspaceRenameDialog.ShowAsync(owner, workspace.Name).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        await model.RenameWorkspaceAsync(workspace, name).ConfigureAwait(true);
    }

    internal static async Task RemoveWorkspaceAsync(Window owner, WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        var request = new ConfirmationRequest(Localization.Welcome.RemoveWorkspaceConfirmationTitle,
            Localization.Welcome.RemoveWorkspaceConfirmationMessage(workspace.Name, workspace.Path),
            Localization.Connection.Remove, Localization.Connection.CancelEditor, true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true))
        {
            return;
        }

        await model.ForgetRecentCommand.ExecuteAsync(workspace).ConfigureAwait(true);
    }
}