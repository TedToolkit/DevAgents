// -----------------------------------------------------------------------
// <copyright file="TaskActionButton.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskActionButton : UserControl
{
    public static readonly StyledProperty<WorkspaceBrowserViewModel?> BrowserProperty =
        AvaloniaProperty.Register<TaskActionButton, WorkspaceBrowserViewModel?>(nameof(Browser));

    public static readonly StyledProperty<object?> RowProperty =
        AvaloniaProperty.Register<TaskActionButton, object?>(nameof(Row));

    public TaskActionButton()
    {
        InitializeComponent();
        PopupCoordinator.Register(TaskActionsMenuButton.Flyout);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AttachBrowserCanExecute(Browser);
        UpdatePrimaryDisabledReason();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachBrowserCanExecute(Browser);
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BrowserProperty)
        {
            DetachBrowserCanExecute(change.OldValue as WorkspaceBrowserViewModel);
            AttachBrowserCanExecute(change.NewValue as WorkspaceBrowserViewModel);
            UpdatePrimaryDisabledReason();
        }
        else if (change.Property == RowProperty)
        {
            UpdatePrimaryDisabledReason();
        }
    }

    private void AttachBrowserCanExecute(WorkspaceBrowserViewModel? browser)
    {
        if (browser is null)
        {
            return;
        }

        browser.ApplyPrimaryTaskActionCommand.CanExecuteChanged -= OnPrimaryCanExecuteChanged;
        browser.ApplyPrimaryTaskActionCommand.CanExecuteChanged += OnPrimaryCanExecuteChanged;
    }

    private void DetachBrowserCanExecute(WorkspaceBrowserViewModel? browser)
    {
        if (browser is null)
        {
            return;
        }

        browser.ApplyPrimaryTaskActionCommand.CanExecuteChanged -= OnPrimaryCanExecuteChanged;
    }

    private void OnPrimaryCanExecuteChanged(object? sender, EventArgs args)
    {
        UpdatePrimaryDisabledReason();
    }

    private void UpdatePrimaryDisabledReason()
    {
        DisabledTooltip.SetReason(PrimaryTaskActionButton, Browser?.PrimaryTaskActionDisabledReason(Row));
        TaskActionsMenuButton.IsEnabled = Browser?.CanOpenTaskActionsMenu(Row) ?? false;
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

    public object? Row
    {
        get
        {
            return GetValue(RowProperty);
        }

        set
        {
            SetValue(RowProperty, value);
        }
    }

    private async void ValidateTask(object? sender, RoutedEventArgs args)
    {
        if (Browser is not { } model || Row is not { } row)
        {
            return;
        }

        await model.ValidateTaskRowCommand.ExecuteAsync(row).ConfigureAwait(true);
    }

    private async void CancelTask(object? sender, RoutedEventArgs args)
    {
        if (Browser is not { } model || Row is not { } row || !model.CanControlRow(row, TaskControlAction.Cancel)
            || model.SelectionKey(row) is not { } key || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var request = new ConfirmationRequest(Localization.Tasks.CancelConfirmationTitle, Localization.Tasks.CancelConfirmationMessage,
            Localization.Tasks.ConfirmCancelTasks, Localization.Tasks.KeepTasks, true);
        if (!await ConfirmationDialog.ConfirmAsync(owner, request).ConfigureAwait(true)
            || model.SelectionKey(row) != key || !model.CanControlRow(row, TaskControlAction.Cancel))
        {
            return;
        }

        await model.CancelTaskCommand.ExecuteAsync(row).ConfigureAwait(true);
    }
}