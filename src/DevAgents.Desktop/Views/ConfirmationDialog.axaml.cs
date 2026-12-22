// -----------------------------------------------------------------------
// <copyright file="ConfirmationDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConfirmationDialog : Window
{
    public ConfirmationDialog()
    {
        InitializeComponent();
    }

    public static Task<bool> ConfirmAsync(Window owner, ConfirmationRequest request)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(request);
        var dialog = new ConfirmationDialog() { DataContext = request, };
        return dialog.ShowDialog<bool>(owner);
    }

    private void CancelClicked(object? sender, RoutedEventArgs args)
    {
        Close(false);
    }

    private void ConfirmClicked(object? sender, RoutedEventArgs args)
    {
        Close(true);
    }
}