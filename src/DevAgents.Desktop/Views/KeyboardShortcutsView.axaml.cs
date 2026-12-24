// -----------------------------------------------------------------------
// <copyright file="KeyboardShortcutsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class KeyboardShortcutsView : UserControl
{
    public event EventHandler? CloseRequested;

    public KeyboardShortcutsView()
    {
        InitializeComponent();
        RefreshGroups();
    }

    public void RefreshGroups()
    {
        ShortcutGroupsList.ItemsSource = DesktopShortcuts.BuildGroups();
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}