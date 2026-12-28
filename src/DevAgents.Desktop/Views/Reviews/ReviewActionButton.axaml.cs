// -----------------------------------------------------------------------
// <copyright file="ReviewActionButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewActionButton : UserControl
{
    public static readonly StyledProperty<ReviewDetailViewModel?> ReviewDetailProperty =
        AvaloniaProperty.Register<ReviewActionButton, ReviewDetailViewModel?>(nameof(ReviewDetail));

    public ReviewActionButton()
    {
        InitializeComponent();
        PopupCoordinator.Register(ReviewActionsMenuButton.Flyout);
    }

    public ReviewDetailViewModel? ReviewDetail
    {
        get
        {
            return GetValue(ReviewDetailProperty);
        }

        set
        {
            SetValue(ReviewDetailProperty, value);
        }
    }

    private async void OnCancelReviewClick(object? sender, RoutedEventArgs args)
    {
        if (ReviewDetail is not { CanCancelReview: true, } detail
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var request = new ConfirmationRequest(
            Localization.Reviews.CancelConfirmationTitle,
            Localization.Reviews.CancelConfirmationMessage,
            Localization.Reviews.ConfirmCancelReview,
            Localization.Reviews.KeepReview,
            true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true)
            || !detail.CanCancelReview)
        {
            return;
        }

        await detail.CancelReviewCommand.ExecuteAsync(null).ConfigureAwait(true);
    }
}