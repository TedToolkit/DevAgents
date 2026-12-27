// -----------------------------------------------------------------------
// <copyright file="NavigationTreeInput.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Views;

internal static class NavigationTreeInput
{
    public static void Attach(TreeView tree, Action<Control, object?> showActions)
    {
        tree.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
        {
            if (!args.GetCurrentPoint(tree).Properties.IsRightButtonPressed || FindItem(args.Source) is null)
            {
                return;
            }

            args.Handled = true;
        }, RoutingStrategies.Tunnel);
        tree.AddHandler(InputElement.PointerReleasedEvent, (_, args) =>
        {
            if (args.InitialPressMouseButton != MouseButton.Right || FindItem(args.Source) is not { } item)
            {
                return;
            }

            args.Handled = true;
            var control = (Control)args.Source!;
            var anchor = control as NavigationNodeLabel ?? (Control?)control.FindAncestorOfType<NavigationNodeLabel>() ?? item;
            showActions(anchor, item.DataContext);
        }, RoutingStrategies.Tunnel);
    }

    private static TreeViewItem? FindItem(object? source)
    {
        return source is Control control ? control as TreeViewItem ?? control.FindAncestorOfType<TreeViewItem>() : null;
    }
}