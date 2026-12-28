// -----------------------------------------------------------------------
// <copyright file="ReviewDetailView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewDetailView : UserControl
{
    public ReviewDetailView()
    {
        InitializeComponent();
    }

    private async void OpenNativeReview(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var url = model.ReviewDetailSource?.PullRequest.Url ?? model.DetailReview?.NativeUrl;
        if (!WorkspaceBrowserView.CanOpenIssueUrl(url, model.ReviewDetailProject) || url is null)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private async void OpenReviewBranch(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || TopLevel.GetTopLevel(this) is not { } top
            || sender is not Button { Tag: string side, })
        {
            return;
        }

        var url = string.Equals(side, "source", StringComparison.Ordinal)
            ? model.ReviewDetailSourceBranchUrl
            : model.ReviewDetailTargetBranchUrl;
        if (!WorkspaceBrowserView.CanOpenIssueUrl(url, model.ReviewDetailProject) || url is null)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }
}