// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskWorkflowView : UserControl
{
    private WorkspaceBrowserViewModel? _attachedBrowser;

    public TaskWorkflowView()
    {
        InitializeComponent();
        WorkflowNeedsInputBox.AddHandler(KeyDownEvent, OnWorkflowNeedsInputKeyDown, RoutingStrategies.Tunnel);
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs args)
    {
        if (_attachedBrowser is not null)
        {
            _attachedBrowser.PropertyChanged -= OnBrowserPropertyChanged;
        }

        _attachedBrowser = DataContext as WorkspaceBrowserViewModel;
        if (_attachedBrowser is null)
        {
            return;
        }

        _attachedBrowser.PropertyChanged += OnBrowserPropertyChanged;
    }

    private void OnBrowserPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(WorkspaceBrowserViewModel.SelectedWorkflowStage)
            || _attachedBrowser?.SelectedWorkflowStage is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() => WorkflowStageDetailScrollViewer.ScrollToEnd(), DispatcherPriority.Loaded);
    }

    private void OnWorkflowNeedsInputKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || (args.KeyModifiers & KeyModifiers.Shift) != 0
            || _attachedBrowser?.SubmitWorkflowNeedsInputCommand.CanExecute(null) != true)
        {
            return;
        }

        args.Handled = true;
        _attachedBrowser.SubmitWorkflowNeedsInputCommand.Execute(null);
    }
}