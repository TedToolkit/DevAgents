// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class NotificationSettingsView : UserControl
{
    private NotificationSettingsViewModel? _viewModel;

    private bool _emailFlyoutOpen;

    public NotificationSettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttachedToVisualTree;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        UnsubscribeViewModel();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs args)
    {
        OnDataContextChanged(sender, args);
    }

    private void OnDataContextChanged(object? sender, EventArgs args)
    {
        UnsubscribeViewModel();
        _viewModel = DataContext as NotificationSettingsViewModel;
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void UnsubscribeViewModel()
    {
        if (_viewModel is null)
        {
            return;
        }

        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = null;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_viewModel is not { } model || !IsEffectivelyVisible)
        {
            return;
        }

        if (args.PropertyName != nameof(NotificationSettingsViewModel.IsEmailEditorOpen))
        {
            return;
        }

        if (FlyoutBase.GetAttachedFlyout(EmailAccountCard) is not FlyoutBase flyout)
        {
            return;
        }

        if (model.IsEmailEditorOpen && !_emailFlyoutOpen)
        {
            Control target = model.Email.HasConfiguredEmailAccount ? SavedEmailAccountRow : ConnectEmailButton;
            flyout.ShowAt(target);
        }
        else if (!model.IsEmailEditorOpen && _emailFlyoutOpen)
        {
            flyout.Hide();
        }
    }

    private async void OpenDocsClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: string url, })
        {
            return;
        }

        await NavigationLinks.OpenExternalUrlAsync(this, url).ConfigureAwait(true);
    }

    private void CloseEmailFlyoutClicked(object? sender, RoutedEventArgs args)
    {
        FlyoutBase.GetAttachedFlyout(EmailAccountCard)?.Hide();
    }

    private void EmailEditorFlyoutOpening(object? sender, EventArgs args)
    {
        _emailFlyoutOpen = true;
    }

    private void EmailEditorFlyoutClosed(object? sender, EventArgs args)
    {
        _emailFlyoutOpen = false;
        if (DataContext is not NotificationSettingsViewModel { IsEmailEditorOpen: true, } viewModel)
        {
            return;
        }

        viewModel.CancelEditEmailAccountCommand.Execute(null);
    }

    private async void RemoveEmailClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not NotificationSettingsViewModel viewModel
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var request = new ConfirmationRequest(
            Localization.Notifications.RemoveConfirmationTitle,
            Localization.Notifications.RemoveConfirmationMessage(viewModel.Email.SavedEmailAddressDisplay),
            Localization.Connection.Remove,
            Localization.Connection.CancelEditor,
            true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true))
        {
            return;
        }

        await viewModel.RemoveEmailAccountCommand.ExecuteAsync(null).ConfigureAwait(true);
    }
}