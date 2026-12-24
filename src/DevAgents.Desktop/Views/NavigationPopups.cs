// -----------------------------------------------------------------------
// <copyright file="NavigationPopups.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal static class NavigationPopups
{
    public static void ShowWorkspaceActions(Control anchor, string directory, Action renameWorkspace, Func<Task> removeWorkspace)
    {
        ShowActions(anchor,
        [
            FolderAction(anchor, directory),
            new(MaterialIconKind.PencilOutline, Localization.Welcome.RenameWorkspace, () =>
            {
                renameWorkspace();
                return Task.CompletedTask;
            }),
            new(MaterialIconKind.DeleteOutline, Localization.Welcome.RemoveFromList, removeWorkspace, true),
        ]);
    }

    public static void ShowRepositoryActions(Control anchor, MaterialIconKind icon, Uri? repository, string? directory)
    {
        var items = new List<NavigationAction>();
        if (repository is not null)
        {
            var label = icon == MaterialIconKind.Github ? Localization.Issues.OpenOnGitHub : Localization.Issues.OpenOnGitLab;
            items.Add(new(icon, label, () => NavigationLinks.OpenRepositoryAsync(anchor, repository)));
        }

        if (directory is not null)
        {
            items.Add(FolderAction(anchor, directory));
        }

        ShowActions(anchor, items);
    }

    private static NavigationAction FolderAction(Control anchor, string directory)
    {
        return new(MaterialIconKind.FolderOpenOutline, Localization.Menu.OpenFolder,
            () => NavigationLinks.OpenFolderAsync(anchor, directory));
    }

    private static void ShowActions(Control anchor, IReadOnlyList<NavigationAction> items)
    {
        if (items.Count == 0)
        {
            return;
        }

        var actions = new StackPanel() { Orientation = Orientation.Horizontal, Spacing = 3, };
        var surface = new Border() { Child = actions, };
        surface.Classes.Add("navigationActionPopup");
        var flyout = new WorkspaceFlyout() { IsFrameless = true, Content = surface, };
        foreach (var action in items)
        {
            var button = IconButton(action.Icon, action.Label);
            if (action.Dangerous)
            {
                button.Classes.Add("danger");
            }

            button.Click += async (_, _) =>
            {
                flyout.Hide();
                await action.Execute().ConfigureAwait(true);
            };
            actions.Children.Add(button);
        }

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

    private sealed record NavigationAction(MaterialIconKind Icon, string Label, Func<Task> Execute, bool Dangerous = false);
}