// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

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

    private void InheritHeaderConnection(object? sender, RoutedEventArgs args)
    {
        ProjectConnectionPicker.Flyout?.Hide();
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        model.InheritScopeConnectionCommand.Execute(null);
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

    private async void OpenIssueTitle(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: ObservedIssue issue, })
        {
            return;
        }

        args.Handled = true;
        await model.OpenScopeIssueAsync(issue).ConfigureAwait(true);
    }

    private void OpenTask(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: TaskOverview task, })
        {
            return;
        }

        model.CloseIssueDetailCommand.Execute(null);
        model.TaskSearch = "";
        model.SelectedTask = task;
        model.SelectedProjectTab = 1;
    }

    private async void OpenIssue(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model)
        {
            return;
        }

        var issue = (sender as Button)?.DataContext as ObservedIssue
            ?? (model.IsIssueDetailOpen ? model.IssueDetailSource : model.SelectedIssue);
        if (issue?.Issue.Url is not { } url || !CanOpenIssueUrl(url, model.IssueProject(issue))
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        args.Handled = true;
        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}