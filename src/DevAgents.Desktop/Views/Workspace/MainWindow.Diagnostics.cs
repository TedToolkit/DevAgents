// -----------------------------------------------------------------------
// <copyright file="MainWindow.Diagnostics.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow
{
    internal void OpenDiagnosticsFlyout()
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.RefreshDiagnosticContextPreview();
        CaptureDiagnosticsButton.Flyout?.ShowAt(CaptureDiagnosticsButton);
    }

    private void DiagnosticsFlyoutOpening(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.RefreshDiagnosticContextPreview();
    }

    private async void CaptureDiagnosticsClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        var result = await viewModel.CaptureDiagnosticSnapshotAsync(CancellationToken.None).ConfigureAwait(true);
        if (result is null)
        {
            return;
        }

        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(result.PromptSnippet).ConfigureAwait(true);
        }

        CaptureDiagnosticsButton.Flyout?.Hide();
    }
}