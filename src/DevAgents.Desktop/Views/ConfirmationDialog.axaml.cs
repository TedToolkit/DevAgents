// -----------------------------------------------------------------------
// <copyright file="ConfirmationDialog.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Views;

internal sealed partial class ConfirmationDialog : UserControl
{
    public ConfirmationDialog()
    {
        InitializeComponent();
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

    private static Task<bool> ShowInFallbackHostAsync(Window owner, ConfirmationRequest request)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new ConfirmationDialog()
        {
            DataContext = request,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Panel? host = OverlayLayer.GetOverlayLayer(owner);
        var usesOverlay = host is not null;
        host ??= owner.Content as Panel;
        if (host is not null)
        {
            var backdrop = new Grid()
            {
                Background = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Children = { dialog, },
            };
            if (usesOverlay && owner.ClientSize.Width > 0 && owner.ClientSize.Height > 0)
            {
                backdrop.Width = owner.ClientSize.Width;
                backdrop.Height = owner.ClientSize.Height;
            }

            void Finish(bool result)
            {
                host.Children.Remove(backdrop);
                tcs.TrySetResult(result);
            }

            backdrop.PointerPressed += (_, args) =>
            {
                if (!ReferenceEquals(args.Source, backdrop))
                {
                    return;
                }

                Finish(false);
                args.Handled = true;
            };
            dialog.Completed += (_, result) => Finish(result);
            host.Children.Add(backdrop);
            return tcs.Task;
        }

        tcs.TrySetResult(false);
        return tcs.Task;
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