// -----------------------------------------------------------------------
// <copyright file="PrototypeWindow.Workspaces.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Views;

internal sealed partial class PrototypeWindow
{
    private IBrush ThemeBrush(string key, IBrush fallback)
    {
        return Avalonia.Application.Current?.TryGetResource(key, ActualThemeVariant, out var value) == true && value is IBrush brush
            ? brush : fallback;
    }

    private void OnWorkspaceMenuClicked(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is not { } model)
        {
            return;
        }

        var menu = new ContextMenu()
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Background = ThemeBrush("PrototypePanelBrush", Brushes.White),
            MinWidth = 280,
        };
        menu.ItemsSource = WorkspaceMenuItems(menu, model);
        WorkspaceMenuButton.ContextMenu = menu;
        menu.Open(WorkspaceMenuButton);
    }

    private List<Control> WorkspaceMenuItems(ContextMenu menu, PrototypeViewModel model)
    {
        var session = model.Session;
        var open = new MenuItem() { Header = "Open Workspace", };
        foreach (var workspace in session.Workspaces)
        {
            open.Items.Add(WorkspaceAction(workspace.Name, () => session.OpenWorkspace(workspace)));
        }

        var items = new List<Control>() { open, new Separator(), WorkspaceMenuHeading("Open workspaces"), };
        items.AddRange(session.OpenWorkspaces.Select(workspace => WorkspaceMenuItem(menu, model, workspace, true)));
        if (session.RecentWorkspaces.Count > 0)
        {
            items.Add(new Separator());
            items.Add(WorkspaceMenuHeading("Recent workspaces"));
            items.AddRange(session.RecentWorkspaces.Select(workspace => WorkspaceMenuItem(menu, model, workspace, false)));
        }

        return items;
    }

    private MenuItem WorkspaceMenuItem(ContextMenu parent, PrototypeViewModel model, PrototypeWorkspace workspace, bool isOpen)
    {
        var session = model.Session;
        var item = WorkspaceAction(workspace.Name, () => session.OpenWorkspace(workspace));
        item.Header = new StackPanel()
        {
            Spacing = 2,
            Children =
            {
                new TextBlock() { Text = workspace.Name, FontWeight = FontWeight.SemiBold, },
                new TextBlock()
                {
                    Text = workspace.Folder, FontSize = 11, Foreground = ThemeBrush("PrototypeMutedTextBrush", Brushes.SlateGray),
                },
            },
        };
        if (isOpen)
        {
            item.ToggleType = MenuItemToggleType.Radio;
            item.IsChecked = workspace == model.SelectedWorkspace;
        }

        var actions = new ContextMenu() { Background = ThemeBrush("PrototypePanelBrush", Brushes.White), };
        actions.Items.Add(WorkspaceAction("Open", () =>
        {
            parent.Close();
            session.OpenWorkspace(workspace);
        }));
        actions.Items.Add(WorkspaceAction("Show in Folder", () => ShowWorkspaceFolder(workspace)));
        actions.Items.Add(WorkspaceAction("Copy Path", () => CopyWorkspacePath(workspace)));
        actions.Items.Add(new Separator());
        if (isOpen)
        {
            actions.Items.Add(WorkspaceAction("Close Window", () => session.CloseWorkspace(workspace)));
        }
        else
        {
            actions.Items.Add(WorkspaceAction("Remove from List", () =>
            {
                session.RemoveRecent(workspace);
                parent.ItemsSource = WorkspaceMenuItems(parent, model);
            }));
        }

        item.ContextMenu = actions;
        return item;
    }

    private static MenuItem WorkspaceMenuHeading(string text)
    {
        return new() { Header = text, IsEnabled = false, FontSize = 11, };
    }

    private static MenuItem WorkspaceAction(string text, Action action)
    {
        var item = new MenuItem() { Header = text, };
        item.Click += (_, _) => action();
        return item;
    }

    private async void ShowWorkspaceFolder(PrototypeWorkspace workspace)
    {
        if (!Directory.Exists(workspace.Folder))
        {
            _viewModel!.Notice = $"Sample workspace folder: {workspace.Folder}";
            return;
        }

        await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(workspace.Folder)).ConfigureAwait(true);
    }

    private async void CopyWorkspacePath(PrototypeWorkspace workspace)
    {
        if (Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(workspace.Folder).ConfigureAwait(true);
    }
}