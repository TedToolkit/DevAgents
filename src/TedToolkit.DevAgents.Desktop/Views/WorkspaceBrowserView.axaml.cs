// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Views;

internal sealed partial class WorkspaceBrowserView : UserControl
{
    public WorkspaceBrowserView()
    {
        InitializeComponent();
    }

    private void SelectEntry(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: WorkspaceProjectEntry entry, })
        {
            return;
        }

        model.SelectEntryCommand.Execute(entry);
    }

    private void IssueSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not ListBox list)
        {
            return;
        }

        model.PreparationSelection = list.SelectedItems?.OfType<ObservedIssue>().ToArray() ?? Array.Empty<ObservedIssue>();
    }

    private void OpenTask(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: TaskOverview task, })
        {
            return;
        }

        model.SelectedTask = task;
        ProjectTabs.SelectedIndex = 1;
    }

    private async void OpenIssue(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || (model.IsIssueDetailOpen ? model.IssueDetailSource : model.SelectedIssue)?.Issue.Url is not { } url
            || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
            || model.SelectedProject?.Registration.Identity is not { } identity
            || !IsProviderIssueUri(identity, url)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private static bool IsProviderIssueUri(RepositoryIdentity identity, Uri issue)
    {
        if (identity.Provider == RepositoryPlatform.GitHub)
        {
            return issue.Scheme == Uri.UriSchemeHttps && string.Equals(issue.Host, "github.com", StringComparison.OrdinalIgnoreCase);
        }

        return issue.Scheme == identity.ApiBaseUri.Scheme
            && issue.Port == identity.ApiBaseUri.Port
            && string.Equals(issue.Host, identity.ApiBaseUri.Host, StringComparison.OrdinalIgnoreCase);
    }
}