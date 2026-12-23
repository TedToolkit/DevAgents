// -----------------------------------------------------------------------
// <copyright file="WorkspaceBrowserView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

using MarkView.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceBrowserView : UserControl
{
    public WorkspaceBrowserView()
    {
        InitializeComponent();
        PopupCoordinator.Register(ProjectConnectionPicker.Flyout);
        PopupCoordinator.Register(TaskStatusFilterButton.Flyout);
        ScrollBarAutoReveal.Attach(IssuesScrollViewer);
        IssueDetailPage.PropertyChanged += ClearIssueHighlightsWhenClosed;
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
        await NavigationLinks.OpenRepositoryAsync(this, (DataContext as WorkspaceBrowserViewModel)?.SelectedRepositoryUrl)
            .ConfigureAwait(true);
    }

    private async void OpenProjectFolder(object? sender, RoutedEventArgs args)
    {
        await NavigationLinks.OpenFolderAsync(this, (DataContext as WorkspaceBrowserViewModel)?.ActiveDirectory).ConfigureAwait(true);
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

    private void AddIssueAnnotation(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || model.AddIssueAnnotationComment(IssueBodyMarkdown.GetSelectedText()) is not { } item)
        {
            return;
        }

        HighlightIssueAnnotation(item);
        Dispatcher.UIThread.Post(() =>
        {
            var editor = IssueAnnotationsPane.GetVisualDescendants().OfType<TextBox>()
                .FirstOrDefault(control => control.Name == "IssueAnnotationCommentEditor" && control.DataContext == item);
            editor?.BringIntoView();
            editor?.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void ClearIssueHighlightsWhenClosed(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != IsVisibleProperty || IssueDetailPage.IsVisible)
        {
            return;
        }

        IssueBodyMarkdown.ClearSelection();
        IssueBodyMarkdown.ClearFind();
    }

    private void LocateIssueAnnotation(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: IssueAnnotationCommentViewModel item, })
        {
            return;
        }

        HighlightIssueAnnotation(item);
    }

    private void HighlightIssueAnnotation(IssueAnnotationCommentViewModel item)
    {
        IssueBodyMarkdown.ClearFind();
        var matches = IssueBodyMarkdown.Find(item.Quote, MarkdownFindOptions.MatchCase);
        if (matches == 0 && item.Quote.Contains('\n', StringComparison.Ordinal)
            && item.Quote.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault() is { } firstLine)
        {
            matches = IssueBodyMarkdown.Find(firstLine, MarkdownFindOptions.MatchCase);
        }

        item.LocationDiagnostic = matches switch
        {
            0 => Localization.Issues.AnnotationTextNotFound,
            > 1 => Localization.Issues.AnnotationMultipleMatches,
            _ => "",
        };
    }

    private void OpenTask(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: TaskOverview task, })
        {
            return;
        }

        model.OpenTaskDetail(task);
    }

    private void CheckTask(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not CheckBox { DataContext: { } row, } check)
        {
            return;
        }

        model.SetTaskChecked(row, check.IsChecked == true);
    }

    private async void CancelSelectedTasks(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || !model.CanCancelSelectedTasks
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var selection = model.TaskSelection.ToArray();
        var request = new ConfirmationRequest(Localization.Tasks.CancelConfirmationTitle, Localization.Tasks.CancelConfirmationMessage,
            Localization.Tasks.ConfirmCancelTasks, Localization.Tasks.KeepTasks, true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true) || !selection.SequenceEqual(model.TaskSelection))
        {
            return;
        }

        await model.ControlSelectedTasksCommand.ExecuteAsync(TaskControlAction.Cancel).ConfigureAwait(true);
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