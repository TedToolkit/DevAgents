// -----------------------------------------------------------------------
// <copyright file="PrototypeWindow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using SukiUI.Controls;

using TedToolkit.DevAgents.Desktop.Prototype.Models;
using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Views;

[Obsolete("Prototype UI is illustrative only and will be removed once production Desktop views are complete.")]
internal sealed partial class PrototypeWindow : SukiWindow
{
    private PrototypeViewModel? _viewModel;

    private ObservableCollection<PrototypeMessage>? _conversation;

    private PrototypeSettingsWindow? _settingsWindow;

    private IPointer? _canvasPointer;

    private Point _canvasOrigin;

    private Vector _canvasOffset;

    public PrototypeWindow()
    {
        InitializeComponent();
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not PrototypeViewModel model)
        {
            return;
        }

        _viewModel = model;
        model.PropertyChanged += OnViewModelChanged;
        model.SettingsRequested += OnSettingsRequested;
        model.FocusChatRequested += OnFocusChatRequested;
        AttachConversation();
    }

    private void OnFocusChatRequested(object? sender, EventArgs e)
    {
        ChatInputBox.Focus();
    }

    private void OnExitClicked(object? sender, RoutedEventArgs e)
    {
        _viewModel?.Session.Exit();
    }

    private void OnCloseWorkspaceClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnNewProjectClicked(object? sender, RoutedEventArgs e)
    {
        _viewModel?.BeginNewProject();
    }

    private void OnCreateProjectClicked(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.TryCreateProject() != true)
        {
            return;
        }

        NewProjectButton.Flyout?.Hide();
    }

    private async void OnCancelTaskClicked(object? sender, RoutedEventArgs e)
    {
        if (_viewModel?.SelectedTask is not { CanCancel: true, } task)
        {
            return;
        }

        var keep = new Button() { Content = "Keep task", };
        var cancel = new Button() { Content = "Cancel task", Foreground = Brushes.White, Background = Brushes.IndianRed, };
        var dialog = new Window()
        {
            Title = "Cancel task?",
            Width = 440,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Background = ThemeBrush("PrototypePanelBrush", Brushes.White),
            ShowInTaskbar = false,
            Content = new StackPanel()
            {
                Margin = new(22),
                Spacing = 16,
                Children =
                {
                    new TextBlock()
                    {
                        Text = $"Cancel {task.Reference} · {task.Title}?", FontSize = 18,
                        FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
                    },
                    new TextBlock()
                    {
                        Text = "Further execution will stop. Existing work and history remain available for recovery.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    new StackPanel()
                    {
                        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8, Children = { keep, cancel, },
                    },
                },
            },
        };
        keep.Click += (_, _) => dialog.Close(false);
        cancel.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(this).ConfigureAwait(true) || !ReferenceEquals(task, _viewModel.SelectedTask))
        {
            return;
        }

        _viewModel.CancelTaskCommand.Execute(null);
    }

    private void OnAgentRowClicked(object? sender, RoutedEventArgs e)
    {
        AgentStatusButton.Flyout?.Hide();
    }

    private void OnDecisionClicked(object? sender, RoutedEventArgs e)
    {
        PendingDecisionButton.Flyout?.Hide();
    }

    private void OnCanvasPressed(object? sender, PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(DependencyViewport).Properties;
        var isNode = e.Source is Control control && (control is Button || control.FindAncestorOfType<Button>() is not null);
        if (_viewModel is null || !(buttons.IsRightButtonPressed || buttons.IsMiddleButtonPressed
                || (buttons.IsLeftButtonPressed && !isNode)))
        {
            return;
        }

        _canvasPointer = e.Pointer;
        _canvasOrigin = e.GetPosition(DependencyViewport);
        _canvasOffset = new(_viewModel.GraphOffsetX, _viewModel.GraphOffsetY);
        e.Pointer.Capture(DependencyViewport);
        e.Handled = true;
    }

    private void OnCanvasMoved(object? sender, PointerEventArgs e)
    {
        if (_canvasPointer != e.Pointer || _viewModel is null)
        {
            return;
        }

        var delta = e.GetPosition(DependencyViewport) - _canvasOrigin;
        _viewModel.GraphOffsetX = _canvasOffset.X + delta.X;
        _viewModel.GraphOffsetY = _canvasOffset.Y + delta.Y;
        e.Handled = true;
    }

    private void OnCanvasReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_canvasPointer != e.Pointer)
        {
            return;
        }

        _canvasPointer = null;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnCanvasCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _canvasPointer = null;
    }

    private void OnCanvasWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_viewModel is null || e.Delta.Y == 0)
        {
            return;
        }

        var previous = _viewModel.GraphZoom;
        var zoom = Math.Clamp(previous * Math.Pow(1.15, e.Delta.Y), 0.25, 3);
        var point = e.GetPosition(DependencyViewport);
        var ratio = zoom / previous;
        _viewModel.GraphOffsetX = point.X - ((point.X - _viewModel.GraphOffsetX) * ratio);
        _viewModel.GraphOffsetY = point.Y - ((point.Y - _viewModel.GraphOffsetY) * ratio);
        _viewModel.GraphZoom = zoom;
        e.Handled = true;
    }

    private void OnFitCanvas(object? sender, RoutedEventArgs e)
    {
        if (_viewModel is null)
        {
            return;
        }

        var graph = _viewModel.DependencyGraph;
        var bounds = DependencyViewport.Bounds;
        var zoom = Math.Clamp(Math.Min(bounds.Width / graph.Width, bounds.Height / graph.Height), 0.25, 3);
        _viewModel.GraphZoom = zoom;
        _viewModel.GraphOffsetX = (bounds.Width - (graph.Width * zoom)) / 2;
        _viewModel.GraphOffsetY = (bounds.Height - (graph.Height * zoom)) / 2;
    }

    private async void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsWindow is not null || _viewModel?.Settings is not { } settings)
        {
            return;
        }

        var window = new PrototypeSettingsWindow() { DataContext = settings, Height = 640, };
        _settingsWindow = window;
        try
        {
            await window.ShowDialog(this).ConfigureAwait(true);
        }
        finally
        {
            _settingsWindow = null;
            _viewModel?.RefreshAllocationPreview();
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PrototypeViewModel.ChatMessages))
        {
            return;
        }

        AttachConversation();
    }

    private void AttachConversation()
    {
        if (_conversation is not null)
        {
            _conversation.CollectionChanged -= OnConversationChanged;
        }

        _conversation = _viewModel?.ChatMessages;
        if (_conversation is not null)
        {
            _conversation.CollectionChanged += OnConversationChanged;
        }

        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private void OnConversationChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ChatScroll.Offset.Y < ChatScroll.Extent.Height - ChatScroll.Viewport.Height - 28)
        {
            return;
        }

        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.SettingsRequested -= OnSettingsRequested;
            _viewModel.FocusChatRequested -= OnFocusChatRequested;
        }

        if (_conversation is null)
        {
            return;
        }

        _conversation.CollectionChanged -= OnConversationChanged;
    }
}