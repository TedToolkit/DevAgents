// -----------------------------------------------------------------------
// <copyright file="ConfirmationDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConfirmationDialog : UserControl
{
    public ConfirmationDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => CancelConfirmationButton.Focus();
    }

    internal event EventHandler<bool>? Completed;

    public static Task<bool> ConfirmAsync(Window owner, ConfirmationRequest request)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(request);
        if (owner is MainWindow main)
        {
            return main.ShowConfirmationAsync(request);
        }

        return ShowInFallbackHostAsync(owner, request);
    }

    internal static Task<bool> ShowAsync(WorkspaceDialogHost host, ConfirmationRequest request)
    {
        host.Dismiss();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new ConfirmationDialog() { DataContext = request, };
        var confirmed = false;
        void Dismissed(object? sender, EventArgs args)
        {
            host.Dismissed -= Dismissed;
            completion.TrySetResult(confirmed);
        }

        dialog.Completed += (_, result) =>
        {
            if (!ReferenceEquals(host.Active, dialog))
            {
                return;
            }

            confirmed = result;
            host.Dismiss();
        };
        host.Dismissed += Dismissed;
        host.Show(dialog);
        return completion.Task;
    }

    private static async Task<bool> ShowInFallbackHostAsync(Window owner, ConfirmationRequest request)
    {
        var overlay = OverlayLayer.GetOverlayLayer(owner);
        if ((overlay ?? owner.Content as Panel) is not { } parent)
        {
            return false;
        }

        var host = new WorkspaceDialogHost() { Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), };
        if (overlay is not null && owner.ClientSize.Width > 0 && owner.ClientSize.Height > 0)
        {
            host.Width = owner.ClientSize.Width;
            host.Height = owner.ClientSize.Height;
        }

        void OnClosed(object? sender, EventArgs args)
        {
            host.Dismiss();
        }

        parent.Children.Add(host);
        owner.Closed += OnClosed;
        try
        {
            return await ShowAsync(host, request).ConfigureAwait(true);
        }
        finally
        {
            owner.Closed -= OnClosed;
            parent.Children.Remove(host);
        }
    }

    private void CancelClicked(object? sender, RoutedEventArgs args)
    {
        Completed?.Invoke(this, false);
    }

    private void ConfirmClicked(object? sender, RoutedEventArgs args)
    {
        Completed?.Invoke(this, true);
    }
}