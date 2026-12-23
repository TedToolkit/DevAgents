// -----------------------------------------------------------------------
// <copyright file="WorkspaceConnectionView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class WorkspaceConnectionView : UserControl
{
    private WorkspaceBrowserViewModel? _viewModel;

    private bool _flyoutOpen;

    public WorkspaceConnectionView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void OnDataContextChanged(object? sender, EventArgs args)
    {
        Unsubscribe();
        _viewModel = DataContext as WorkspaceBrowserViewModel;
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        OnDataContextChanged(sender, args);
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        Unsubscribe();
    }

    private void Unsubscribe()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelChanged;
        _viewModel = null;
    }

    private async void OnViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_viewModel is not { } model || !IsEffectivelyVisible)
        {
            return;
        }

        if (args.PropertyName == nameof(WorkspaceBrowserViewModel.ShowConnectionEditor))
        {
            if (AddConnectionButton.Flyout is not FlyoutBase flyout)
            {
                return;
            }

            if (model.ShowConnectionEditor && !_flyoutOpen)
            {
                flyout.ShowAt(AddConnectionButton);
            }
            else if (!model.ShowConnectionEditor && _flyoutOpen)
            {
                flyout.Hide();
            }

            return;
        }

        if (args.PropertyName != nameof(WorkspaceBrowserViewModel.DeviceChallenge) || model.DeviceChallenge is null)
        {
            return;
        }

        await CopyCodeAsync().ConfigureAwait(true);
        await OpenBrowserAsync().ConfigureAwait(true);
    }

    private void EditorFlyoutOpening(object? sender, EventArgs args)
    {
        _flyoutOpen = true;
        if (sender is FlyoutBase flyout)
        {
            PopupCoordinator.Register(flyout);
        }

        if (_viewModel is not { ShowConnectionEditor: false, })
        {
            return;
        }

        _viewModel.NewConnectionCommand.Execute(null);
    }

    private void EditorFlyoutClosed(object? sender, EventArgs args)
    {
        _flyoutOpen = false;
        if (_viewModel is not { ShowConnectionEditor: true, IsBusy: false, })
        {
            return;
        }

        _viewModel.CancelConnectionEditorCommand.Execute(null);
    }

    private async void RemoveConnectionClicked(object? sender, RoutedEventArgs args)
    {
        if (_viewModel is not { } model || sender is not Button { DataContext: ConnectionObservation account, }
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var request = new ConfirmationRequest(Localization.Connection.RemoveConfirmationTitle,
            Localization.Connection.RemoveConfirmationMessage(account.DisplayName, account.AccountHandle),
            Localization.Connection.Remove, Localization.Connection.CancelEditor, true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true)
            || model.Connections.FirstOrDefault(item => item.Connection.Id == account.Connection.Id) is not { } current)
        {
            return;
        }

        await model.RemoveConnectionCommand.ExecuteAsync(current).ConfigureAwait(true);
    }

    private async void CopyDeviceCode(object? sender, RoutedEventArgs args)
    {
        await CopyCodeAsync().ConfigureAwait(true);
    }

    private async void OpenDocsClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string url, }
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        try
        {
            await top.Launcher.LaunchUriAsync(uri).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // Ignore launcher unavailability.
        }
    }

    private async void OpenDeviceBrowser(object? sender, RoutedEventArgs args)
    {
        await OpenBrowserAsync().ConfigureAwait(true);
    }

    private async Task CopyCodeAsync()
    {
        if (_viewModel?.DeviceChallenge is not { } challenge || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(challenge.UserCode).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // The visible device code can still be selected and copied manually.
        }
    }

    private async Task OpenBrowserAsync()
    {
        if (_viewModel?.DeviceChallenge is not { } challenge || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        try
        {
            await top.Launcher.LaunchUriAsync(challenge.VerificationUri).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException or NotSupportedException)
        {
            // The official verification URL remains visible when the launcher is unavailable.
        }
    }
}