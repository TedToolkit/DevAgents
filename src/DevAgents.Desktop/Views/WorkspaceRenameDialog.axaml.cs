// -----------------------------------------------------------------------
// <copyright file="WorkspaceRenameDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceRenameDialog : Window
{
    public WorkspaceRenameDialog()
    {
        InitializeComponent();
    }

    public static Task<string?> ShowAsync(Window owner, string name)
    {
        var dialog = new WorkspaceRenameDialog();
        dialog.WorkspaceNameInput.Text = name;
        dialog.Opened += (_, _) =>
        {
            dialog.WorkspaceNameInput.Focus();
            dialog.WorkspaceNameInput.SelectAll();
        };
        return dialog.ShowDialog<string?>(owner);
    }

    private void NameChanged(object? sender, TextChangedEventArgs args)
    {
        if (RenameButton is null)
        {
            return;
        }

        RenameButton.IsEnabled = !string.IsNullOrWhiteSpace(WorkspaceNameInput.Text);
    }

    private void RenameClicked(object? sender, RoutedEventArgs args)
    {
        if (string.IsNullOrWhiteSpace(WorkspaceNameInput.Text))
        {
            return;
        }

        Close(WorkspaceNameInput.Text.Trim());
    }

    private void CancelClicked(object? sender, RoutedEventArgs args)
    {
        Close(null);
    }
}