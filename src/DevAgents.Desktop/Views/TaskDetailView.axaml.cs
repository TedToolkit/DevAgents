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

    private async void OpenTaskTargetBranch(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel { TaskTargetBranchUrl: { } url, })
        {
            return;
        }

        args.Handled = true;
        await NavigationLinks.OpenExternalUriAsync(this, url).ConfigureAwait(true);
    }
}