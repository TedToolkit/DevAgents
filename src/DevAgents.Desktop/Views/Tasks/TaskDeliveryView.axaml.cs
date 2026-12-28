// -----------------------------------------------------------------------
// <copyright file="TaskDeliveryView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDeliveryView : UserControl
{
    public TaskDeliveryView()
    {
        InitializeComponent();
    }

    private void OnNonSelectableListSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: not null, } listBox)
        {
            return;
        }

        listBox.SelectedItem = null;
    }
}