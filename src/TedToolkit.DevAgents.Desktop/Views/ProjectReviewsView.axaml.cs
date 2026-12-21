// -----------------------------------------------------------------------
// <copyright file="ProjectReviewsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Views;

internal sealed partial class ProjectReviewsView : UserControl
{
    public ProjectReviewsView()
    {
        InitializeComponent();
    }

    private async void OpenReview(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || model.SelectedReview?.NativeUrl is not { } url
            || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)
            || model.SelectedProject?.Registration.Identity is not { } identity
            || !IsProviderReviewUri(identity, url) || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private static bool IsProviderReviewUri(RepositoryIdentity identity, Uri url)
    {
        if (identity.Provider == RepositoryPlatform.GitHub)
        {
            return url.Scheme == Uri.UriSchemeHttps && string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase);
        }

        return url.Scheme == identity.ApiBaseUri.Scheme && url.Port == identity.ApiBaseUri.Port
            && string.Equals(url.Host, identity.ApiBaseUri.Host, StringComparison.OrdinalIgnoreCase);
    }
}