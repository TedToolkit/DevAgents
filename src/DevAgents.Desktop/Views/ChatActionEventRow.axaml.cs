// -----------------------------------------------------------------------
// <copyright file="ChatActionEventRow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ChatActionEventRow : UserControl
{
    public ChatActionEventRow()
    {
        InitializeComponent();
    }

    private async void TargetPillClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not ChatActionEventViewModel model)
        {
            return;
        }

        if (model.Event.TargetUrl is { } uri
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && TopLevel.GetTopLevel(this) is { } top)
        {
            await top.Launcher.LaunchUriAsync(uri).ConfigureAwait(true);
            return;
        }

        if (this.FindAncestorOfType<MainWindow>()?.DataContext is not WorkspaceViewModel workspace)
        {
            return;
        }

        await workspace.OpenChatActionTargetCommand.ExecuteAsync(model).ConfigureAwait(true);
    }
}