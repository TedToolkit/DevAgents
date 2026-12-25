// -----------------------------------------------------------------------
// <copyright file="TaskDetailView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskDetailView : UserControl
{
    public TaskDetailView()
    {
        InitializeComponent();
    }

    private void TaskFieldEditingFinished(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.FlushTaskDefinitionAutoSaveImmediate();
    }

    private void TaskTitleLostFocus(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.FlushTaskDefinitionAutoSaveImmediate();
    }

    private void TaskFieldComboSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (args.RemovedItems.Count == 0 && args.AddedItems.Count == 0)
        {
            return;
        }

        if (DataContext is not WorkspaceBrowserViewModel model || !model.IsEditingTaskDefinition)
        {
            return;
        }

        model.FlushTaskDefinitionAutoSaveImmediate();
    }

    private void RelatedWorkPickerClicked(object? sender, RoutedEventArgs args)
    {
        AddDependencyButton.Flyout?.Hide();
        AddRelatedIssueButton.Flyout?.Hide();
    }
}