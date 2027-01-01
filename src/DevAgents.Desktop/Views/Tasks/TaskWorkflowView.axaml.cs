// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Threading;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskWorkflowView : UserControl
{
    private WorkspaceBrowserViewModel? _attachedBrowser;

    public TaskWorkflowView()
    {
        InitializeComponent();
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
        if (_attachedBrowser?.SelectedWorkflowStage is null
            || (args.PropertyName != nameof(WorkspaceBrowserViewModel.SelectedWorkflowStage)
                && !(args.PropertyName == nameof(WorkspaceBrowserViewModel.IsSubmittingWorkflowNeedsInput)
                    && _attachedBrowser.IsSubmittingWorkflowNeedsInput)))
        {
            return;
        }

        Dispatcher.UIThread.Post(() => WorkflowStageDetailScrollViewer.ScrollToEnd(), DispatcherPriority.Loaded);
    }
}