// -----------------------------------------------------------------------
// <copyright file="NavigationPopups.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal static class NavigationPopups
{
    public static void ShowWorkspaceActions(Window owner, Control anchor, WorkspaceBrowserViewModel model, RecentWorkspace workspace)
    {
        var actions = new StackPanel() { Orientation = Orientation.Horizontal, Spacing = 3, };
        var surface = new Border() { Child = actions, };
        surface.Classes.Add("workspaceActionPopup");
        var flyout = new Flyout() { Content = surface, };
        var rename = IconButton(MaterialIconKind.PencilOutline, Localization.Welcome.RenameWorkspace);
        rename.Click += async (_, _) =>
        {
            flyout.Hide();
            await WorkspaceWelcomeView.RenameWorkspaceAsync(owner, model, workspace).ConfigureAwait(true);
        };
        var remove = IconButton(MaterialIconKind.DeleteOutline, Localization.Welcome.RemoveFromList);
        remove.Classes.Add("danger");
        remove.Click += async (_, _) =>
        {
            flyout.Hide();
            await WorkspaceWelcomeView.RemoveWorkspaceAsync(owner, model, workspace).ConfigureAwait(true);
        };
        actions.Children.Add(rename);
        actions.Children.Add(remove);
        PopupCoordinator.Register(flyout);
        flyout.ShowAt(anchor, true);
    }

    public static void ShowBreadcrumbChoices(Control anchor, IReadOnlyList<WorkspaceBreadcrumb> choices)
    {
        if (choices.Count == 0)
        {
            return;
        }

        var flyout = new BreadcrumbMenu(choices).Flyout;
        PopupCoordinator.Register(flyout);
        flyout.ShowAt(anchor, true);
    }

    public static void ShowBreadcrumbChoices(Control anchor, Func<Task<IReadOnlyList<WorkspaceBreadcrumb>>> choices)
    {
        var flyout = new BreadcrumbMenu(choices).Flyout;
        PopupCoordinator.Register(flyout);
        flyout.ShowAt(anchor, true);
    }

    private static Button IconButton(MaterialIconKind icon, string label)
    {
        var button = new Button()
        {
            Content = new MaterialIcon() { Kind = icon, Width = 19, Height = 19, },
            Width = 36,
            Height = 34,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Classes.Add("breadcrumb");
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }
}