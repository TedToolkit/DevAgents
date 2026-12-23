// -----------------------------------------------------------------------
// <copyright file="TaskDetailView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDetailView : UserControl
{
    public TaskDetailView()
    {
        InitializeComponent();
    }

    private void ExpandDefinition(object? sender, RoutedEventArgs args)
    {
        SetDefinitionSections(true);
    }

    private void CollapseDefinition(object? sender, RoutedEventArgs args)
    {
        SetDefinitionSections(false);
    }

    private void SetDefinitionSections(bool expanded)
    {
        foreach (var section in DefinitionSections.Children.OfType<Expander>())
        {
            section.IsExpanded = expanded;
        }
    }
}