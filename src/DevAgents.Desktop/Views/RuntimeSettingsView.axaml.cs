// -----------------------------------------------------------------------
// <copyright file="RuntimeSettingsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Views;

internal sealed partial class RuntimeSettingsView : UserControl
{
    public event EventHandler? CloseRequested;

    public RuntimeSettingsView()
    {
        InitializeComponent();
    }

    public void SelectConnections()
    {
        SettingsTabs.SelectedItem = ConnectionsTab;
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void HelpFlyoutOpening(object? sender, EventArgs args)
    {
        if (sender is not FlyoutBase flyout)
        {
            return;
        }

        PopupCoordinator.Register(flyout);
    }
}