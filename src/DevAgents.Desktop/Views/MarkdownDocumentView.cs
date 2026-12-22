// -----------------------------------------------------------------------
// <copyright file="MarkdownDocumentView.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;

using MarkView.Avalonia;
using MarkView.Avalonia.Rendering;

namespace DevAgents.Desktop.Views;

internal sealed class MarkdownDocumentView : MarkdownViewer
{
    public MarkdownDocumentView()
    {
        IsVirtualizationEnabled = false;
        IsLazyRenderingEnabled = false;
        AreTaskListsInteractive = false;
        UrlTransform = TransformUrl;
        LinkClicked += OpenLink;
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(MarkdownViewer);
        }
    }

    private string? TransformUrl(string url, MarkdownUrlKind kind)
    {
        if (kind == MarkdownUrlKind.Link && url.StartsWith('#', StringComparison.Ordinal))
        {
            return url;
        }

        if (!Uri.TryCreate(BaseUri, url, out var target) && !Uri.TryCreate(url, UriKind.Absolute, out target))
        {
            return null;
        }

        return IsWebUri(target) ? target.AbsoluteUri : null;
    }

    private static bool IsWebUri(Uri uri)
    {
        return uri.IsAbsoluteUri && string.IsNullOrEmpty(uri.UserInfo)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    private async void OpenLink(object? sender, LinkClickedEventArgs args)
    {
        if (!Uri.TryCreate(args.Url, UriKind.Absolute, out var uri) || !IsWebUri(uri)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        args.Handled = true;
        await top.Launcher.LaunchUriAsync(uri).ConfigureAwait(true);
    }
}