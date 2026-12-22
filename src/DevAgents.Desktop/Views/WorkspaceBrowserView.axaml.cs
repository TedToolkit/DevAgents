// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceBrowserView : UserControl
{
    public WorkspaceBrowserView()
    {
        InitializeComponent();
        PopupCoordinator.Register(ProjectConnectionPicker.Flyout);
        PopupCoordinator.Register(PrepareMenuButton.Flyout);
    }

    internal static bool CanOpenIssueUrl(Uri? url, ProjectObservation? project)
    {
        if (url is null || project is null || !string.IsNullOrEmpty(url.UserInfo))
        {
            return false;
        }

        if (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
        {
            return false;
        }

        var apiUri = project.Registration.Identity.ApiBaseUri;
        if (project.Registration.Identity.Provider == RepositoryPlatform.GitHub
            && string.Equals(apiUri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return url.Scheme == Uri.UriSchemeHttps
                && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(url.Host, apiUri.Host, StringComparison.OrdinalIgnoreCase)
            && url.Port == apiUri.Port;
    }

    private void SelectEntry(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: WorkspaceProjectEntry entry, })
        {
            return;
        }

        model.SelectEntryCommand.Execute(entry);
    }

    private void ChooseHeaderConnection(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: ConnectionObservation connection, })
        {
            return;
        }

        ProjectConnectionPicker.Flyout?.Hide();
        model.ChooseProjectConnectionCommand.Execute(connection);
    }

    private void AddHeaderConnection(object? sender, RoutedEventArgs args)
    {
        ProjectConnectionPicker.Flyout?.Hide();
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.AddProjectConnectionCommand.Execute(null);
    }

    private async void OpenProjectRepository(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel { SelectedRepositoryUrl: { } url, }
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private async void OpenProjectFolder(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel { ActiveDirectory: { } directory, }
            || !Directory.Exists(directory) || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory)).ConfigureAwait(true);
    }

    private void ToggleIssueSelection(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || sender is not CheckBox { DataContext: ObservedIssue issue, IsChecked: bool isChecked, })
        {
            return;
        }

        model.SetIssueChecked(issue, isChecked);
    }

    private void FilterIssueMetadata(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || sender is not Button { Tag: string qualifier, CommandParameter: string value, })
        {
            return;
        }

        model.Search = IssueQuery.Toggle(model.Search, new(qualifier, value));
    }

    private void OpenIssueRow(object? sender, TappedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Control { DataContext: ObservedIssue issue, })
        {
            return;
        }

        if (args.Source is Avalonia.Visual visual
            && (visual is Button || visual.GetVisualAncestors().OfType<Button>().Any()))
        {
            return;
        }

        model.SelectedIssue = issue;
        model.OpenIssueDetailCommand.Execute(null);
        args.Handled = true;
    }

    private void IssueListKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || DataContext is not WorkspaceBrowserViewModel { SelectedIssue: not null, } model
            || (args.Source is Avalonia.Visual visual && (visual is Button || visual.GetVisualAncestors().OfType<Button>().Any())))
        {
            return;
        }

        model.OpenIssueDetailCommand.Execute(null);
        args.Handled = true;
    }

    private void OpenTask(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: TaskOverview task, })
        {
            return;
        }

        model.TaskSearch = "";
        model.SelectedTask = task;
        ProjectTabs.SelectedIndex = 1;
    }

    private async void OpenIssue(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || (model.IsIssueDetailOpen ? model.IssueDetailSource : model.SelectedIssue)?.Issue.Url is not { } url
            || !CanOpenIssueUrl(url, model.SelectedProject)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}