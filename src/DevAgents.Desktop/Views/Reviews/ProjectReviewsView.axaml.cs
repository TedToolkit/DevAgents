// -----------------------------------------------------------------------
// <copyright file="ProjectReviewsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ProjectReviewsView : UserControl
{
    public ProjectReviewsView()
    {
        InitializeComponent();
    }

    private void FilterReviewMetadata(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || sender is not Button { Tag: string qualifier, CommandParameter: string value, })
        {
            return;
        }

        if (qualifier == "project")
        {
            // A recycled row can change scope between pointer down and click.
            if (sender is not Button { DataContext: ObservedReview review, }
                || string.IsNullOrWhiteSpace(value) || model.ReviewProjectPath(review) != value)
            {
                return;
            }

            args.Handled = true;
        }

        model.ReviewSearch = ReviewQuery.Engine.Toggle(model.ReviewSearch, new(qualifier, value));
    }

    private async void OpenReviewTitle(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || sender is not Button { DataContext: ObservedReview review, })
        {
            return;
        }

        args.Handled = true;
        await model.OpenScopeReviewAsync(review).ConfigureAwait(true);
    }

    private async void OpenReview(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        Uri? url = null;
        ProjectObservation? project = null;
        if (sender is Button { DataContext: ObservedReview review, })
        {
            url = review.PullRequest.Url;
            project = model.ReviewProject(review);
        }
        else if (model.SelectedReview?.NativeUrl is { } managedUrl)
        {
            url = managedUrl;
            project = model.SelectedProject;
        }

        if (!WorkspaceBrowserView.CanOpenIssueUrl(url, project) || url is null)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}