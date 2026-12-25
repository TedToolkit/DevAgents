// -----------------------------------------------------------------------
// <copyright file="ProjectSetupView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ProjectSetupView : UserControl
{
    public ProjectSetupView()
    {
        InitializeComponent();
    }

    private async void OpenDefaultBranch(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || (model.SelectedSetupBranchUrl ?? model.DefaultBranchUrl) is not { } url)
        {
            return;
        }

        await NavigationLinks.OpenRepositoryAsync(this, url).ConfigureAwait(true);
    }

    private void CommitSetupOnLostFocus(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        _ = model.CommitProjectSetupAsync();
    }
}