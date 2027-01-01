// -----------------------------------------------------------------------
// <copyright file="ReviewActionButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewActionButton : UserControl
{
    public static readonly StyledProperty<WorkspaceBrowserViewModel?> BrowserProperty =
        AvaloniaProperty.Register<ReviewActionButton, WorkspaceBrowserViewModel?>(nameof(Browser));

    public static readonly StyledProperty<ObservedReview?> ReviewProperty =
        AvaloniaProperty.Register<ReviewActionButton, ObservedReview?>(nameof(Review));

    public ReviewActionButton()
    {
        InitializeComponent();
        UpdateState();
    }

    public WorkspaceBrowserViewModel? Browser
    {
        get
        {
            return GetValue(BrowserProperty);
        }

        set
        {
            SetValue(BrowserProperty, value);
        }
    }

    public ObservedReview? Review
    {
        get
        {
            return GetValue(ReviewProperty);
        }

        set
        {
            SetValue(ReviewProperty, value);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachBrowser(Browser);
        UpdateState();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachBrowser(Browser);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BrowserProperty)
        {
            DetachBrowser(change.OldValue as WorkspaceBrowserViewModel);
            AttachBrowser(change.NewValue as WorkspaceBrowserViewModel);
            UpdateState();
        }
        else if (change.Property == ReviewProperty)
        {
            UpdateState();
        }
    }

    private void AttachBrowser(WorkspaceBrowserViewModel? browser)
    {
        if (browser is null)
        {
            return;
        }

        browser.PropertyChanged -= OnBrowserPropertyChanged;
        browser.PropertyChanged += OnBrowserPropertyChanged;
    }

    private void DetachBrowser(WorkspaceBrowserViewModel? browser)
    {
        if (browser is null)
        {
            return;
        }

        browser.PropertyChanged -= OnBrowserPropertyChanged;
    }

    private void OnBrowserPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(WorkspaceBrowserViewModel.ReviewPresentationRevision))
        {
            return;
        }

        UpdateState();
    }

    private void UpdateState()
    {
        var status = Browser?.ResolveObservedReviewStatus(Review) ?? ReviewExecutionStatus.Idle;
        var hasTarget = Browser is not null && Review is not null;
        var canRun = hasTarget && ReviewStatusPresentation.CanRunPrimary(status);

        ActionControl.PrimaryText = ReviewStatusPresentation.PrimaryActionText(status);
        ActionControl.PrimaryIcon = ReviewStatusPresentation.PrimaryActionIcon(status);
        ActionControl.PrimaryIconBrush = ReviewStatusPresentation.PrimaryActionBrush(status);
        ActionControl.IsPrimaryEnabled = canRun;
        ActionControl.IsMenuEnabled = canRun;
        CancelReviewMenuItem.IsEnabled = hasTarget && ReviewStatusPresentation.CanCancel(status);
    }

    private async void OnCancelReviewClick(object? sender, RoutedEventArgs args)
    {
        if (Browser is not { } browser
            || Review is not { } review
            || !ReviewStatusPresentation.CanCancel(browser.ResolveObservedReviewStatus(review))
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
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true))
        {
            return;
        }

        await browser.CancelReviewRowCommand.ExecuteAsync(review).ConfigureAwait(true);
    }
}