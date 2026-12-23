// -----------------------------------------------------------------------
// <copyright file="WorkspaceRenameDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceRenameDialog : UserControl
{
    public WorkspaceRenameDialog()
    {
        InitializeComponent();
    }

    public WorkspaceRenameDialog(string name)
        : this()
    {
        WorkspaceNameInput.Text = name;
        Loaded += (_, _) =>
        {
            WorkspaceNameInput.Focus();
            WorkspaceNameInput.SelectAll();
        };
    }

    public event EventHandler? CloseRequested;

    public event EventHandler<string>? RenameRequested;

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
        Rename();
    }

    private void Rename()
    {
        if (string.IsNullOrWhiteSpace(WorkspaceNameInput.Text))
        {
            return;
        }

        RenameRequested?.Invoke(this, WorkspaceNameInput.Text.Trim());
    }

    private void CancelClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void DialogKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Enter)
        {
            Rename();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            args.Handled = true;
        }
    }
}