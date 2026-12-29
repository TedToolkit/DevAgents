// -----------------------------------------------------------------------
// <copyright file="MainWindow.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;

using SukiUI.Controls;

namespace DevAgents.Desktop.Views;

internal sealed partial class MainWindow : SukiWindow
{
    private readonly CancellationTokenSource _monitorCancellation = new();

    private readonly NavigationStickyHeaders _stickyHeaders;

    private Task? _monitor;

    private bool _initialized;

    private bool _exitRequested;

    private bool _closing;

    private bool _readyToClose;

    private (Guid Id, int Revision)? _lastPendingDecision;

    private bool _followChatBottom = true;

    public MainWindow()
    {
        InitializeComponent();
#if DEBUG
        var trial = Environment.GetEnvironmentVariable("DEVAGENTS_TRIAL");
        var focus = Environment.GetEnvironmentVariable("DEVAGENTS_TRIAL_LABEL");
        Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL", null);
        Environment.SetEnvironmentVariable("DEVAGENTS_TRIAL_LABEL", null);
        AddDebugBadge(focus ?? Environment.GetEnvironmentVariable("DEVAGENTS_DEBUG_TITLE"), trial);
#endif

        ChatImageStrip.Items.CollectionChanged += (_, _) => UpdateChatImageNavigation();
        ChatComposer.AddHandler(DragDrop.DragOverEvent, ChatDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        ChatComposer.AddHandler(DragDrop.DropEvent, DropChatImages, RoutingStrategies.Bubble, handledEventsToo: true);
        StatusBar.AttachUsageHost(UsagePopupHost, UsagePopupPresenter);
        StatusBar.SettingsRequested += (_, section) =>
        {
            if (DataContext is not WorkspaceViewModel model)
            {
                return;
            }

            ShowSettings(model, section);
        };
        Deactivated += (_, _) => StatusBar.DismissUsage();
        _stickyHeaders = new(NavigationTree);
        StickyNavigationRows.ItemsSource = _stickyHeaders.Rows;
        NavigationSearchBox.TextChanged += (_, _) => _stickyHeaders.Invalidate();
        NavigationTreeInput.Attach(NavigationTree, ShowNavigationActions);
        NavigationTree.AddHandler(PointerPressedEvent, (_, _) =>
            _projectBeforeTreePress = NavigationTree.SelectedItem as WorkspaceProjectEntry, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnWindowPointerPressed, RoutingStrategies.Tunnel);
        DataContextChanged += (_, _) => AttachDeferredSurfaceHooks();
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += (_, _) => FinishChatTransition();
        Activated += (_, _) => UpdateWindowFocusState();
        Deactivated += (_, _) => UpdateWindowFocusState();
        VisibilityStateChanged += (_, _) => UpdateWindowFocusState();
    }

#if DEBUG
    private static void AddReturnButton(DockPanel content, Guid handle)
    {
        var label = $"← {Localization.Tasks.Delivery}";
        var feedback = new Button() { Content = label, Margin = new(12, 0, 0, 0), };
        feedback.Click += async (_, _) =>
        {
            feedback.IsEnabled = false;
            try
            {
                feedback.Content = await ReturnToOwnerAsync(handle).ConfigureAwait(true)
                    ? label
                    : Localization.Setup.RevisionUnavailable;
            }
            finally
            {
                feedback.IsEnabled = true;
            }
        };
        DockPanel.SetDock(feedback, Dock.Right);
        content.Children.Insert(1, feedback);
    }

    private void AddDebugBadge(string? description, string? trial)
    {
        var label = DebugLabel(description);
        var content = new DockPanel() { LastChildFill = true, };
        content.Children.Add(new Material.Icons.Avalonia.MaterialIcon()
        {
            Kind = Material.Icons.MaterialIconKind.AlertOutline,
            Width = 18,
            Height = 18,
            Margin = new(0, 0, 8, 0),
            Foreground = Avalonia.Media.Brush.Parse("#984B05"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (Guid.TryParseExact(trial, "N", out var handle) && handle != Guid.Empty)
        {
            AddReturnButton(content, handle);
        }

        content.Children.Add(new TextBlock()
        {
            Text = label,
            TextAlignment = Avalonia.Media.TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            FontSize = 13,
            FontWeight = Avalonia.Media.FontWeight.SemiBold,
            Foreground = Avalonia.Media.Brush.Parse("#713400"),
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
            MaxLines = 2,
        });
        var badge = new Border()
        {
            Background = Avalonia.Media.Brush.Parse("#FFF0D5"),
            BorderBrush = Avalonia.Media.Brush.Parse("#EDC48B"),
            BorderThickness = new(0, 0, 0, 1),
            Padding = new(16, 6),
            Child = content,
        };
        ToolTip.SetTip(badge, label);
        DockPanel.SetDock(badge, Dock.Top);
        Content = null;
        Content = new DockPanel() { Children = { badge, ChatMotionRoot, }, };
    }

    internal static async Task<bool> ReturnToOwnerAsync(Guid handle)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var pipe = new System.IO.Pipes.NamedPipeClientStream(".", "DevAgents-" + handle.ToString("N")[..12],
                System.IO.Pipes.PipeDirection.InOut,
                System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
            await using var lifetime = pipe.ConfigureAwait(false);
            await pipe.ConnectAsync(1500, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(handle.ToByteArray(), timeout.Token).ConfigureAwait(false);
            var reply = new byte[1];
            return await pipe.ReadAsync(reply, timeout.Token).ConfigureAwait(false) == 1 && reply[0] == 1;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static string DebugLabel(string? description)
    {
        return string.IsNullOrWhiteSpace(description) ? "Debug" : $"Debug    |    {description.Trim()}";
    }
#endif

    private void UpdateWindowFocusState()
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.Notifications.SetWindowFocused(IsActive && IsShownAndUnminimized);
    }

    private WorkspaceViewModel? _surfaceHookedModel;

    private void OnRestartToUpdateRequested(object? sender, EventArgs args)
    {
        RequestExplicitExit();
    }

    private async void OnExternalUpdateUriRequested(object? sender, Uri uri)
    {
        _ = sender;
        await NavigationLinks.OpenExternalUriAsync(this, uri).ConfigureAwait(true);
    }

    private void AttachDeferredSurfaceHooks()
    {
        if (ReferenceEquals(_surfaceHookedModel, DataContext))
        {
            return;
        }

        if (_surfaceHookedModel is not null)
        {
            _surfaceHookedModel.Browser.Delivery.OpenPreviewFeedback = null;
            _surfaceHookedModel.PropertyChanged -= OnDeferredSurfaceModelChanged;
            _surfaceHookedModel.Browser.PropertyChanged -= OnDeferredSurfaceBrowserChanged;
        }

        _surfaceHookedModel = DataContext as WorkspaceViewModel;
        if (_surfaceHookedModel is null)
        {
            return;
        }

        _surfaceHookedModel.Browser.Delivery.OpenPreviewFeedback = OpenPreviewFeedbackAsync;
        _surfaceHookedModel.PropertyChanged += OnDeferredSurfaceModelChanged;
        _surfaceHookedModel.Browser.PropertyChanged += OnDeferredSurfaceBrowserChanged;
        EnsureDeferredSurfaces(_surfaceHookedModel);
    }

    private void OnDeferredSurfaceModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if ((args.PropertyName == nameof(WorkspaceViewModel.IsComposingFeedback)
                && sender is WorkspaceViewModel { IsComposingFeedback: false, })
            || (args.PropertyName == nameof(WorkspaceViewModel.ChatDiagnostic)
                && sender is WorkspaceViewModel model && model.ChatDiagnostic == Localization.ProjectSettings.OutdatedFeedback))
        {
            RestoreChatComposer();
        }

        if (sender is not WorkspaceViewModel viewModel
            || args.PropertyName is not (nameof(WorkspaceViewModel.ShowReviews) or nameof(WorkspaceViewModel.IsChatSessionActive)))
        {
            return;
        }

        EnsureDeferredSurfaces(viewModel);
    }

    private void OnDeferredSurfaceBrowserChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel || args.PropertyName != nameof(WorkspaceBrowserViewModel.ShowWelcome))
        {
            return;
        }

        EnsureDeferredSurfaces(viewModel);
    }

    private void EnsureDeferredSurfaces(WorkspaceViewModel viewModel)
    {
        if (viewModel.IsChatSessionActive)
        {
            AttachChatSession();
        }

        if (!viewModel.Browser.ShowWelcome && BrowserSurfaceHost.Content is null)
        {
            using var work = new UiWorkScope();
            BrowserSurfaceHost.Content = new WorkspaceBrowserView() { DataContext = viewModel.Browser, };
        }

        if (!viewModel.ShowReviews || ReviewsSurfaceHost.Content is not null)
        {
            return;
        }

        using var reviewWork = new UiWorkScope();
        ReviewsSurfaceHost.Content = new ProjectReviewsView() { DataContext = viewModel.Browser, };
    }

    private void AttachChatSession()
    {
        if (_closing)
        {
            return;
        }

        Deferred.Attach(ChatHistory);
        Deferred.Attach(ChatLayout);
    }

    internal Func<bool>? CanHideToTray { get; set; }

    internal event EventHandler? VisibilityStateChanged;

    internal bool IsShownAndUnminimized
    {
        get
        {
            return IsVisible && WindowState != WindowState.Minimized;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsVisibleProperty && change.Property != WindowStateProperty)
        {
            return;
        }

        if (!IsShownAndUnminimized && DataContext is WorkspaceViewModel { IsDictating: true, } model)
        {
            model.StopDictationCommand.Execute(null);
        }

        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void HideToTray()
    {
        ShowInTaskbar = false;
        Hide();
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void RestoreFromTray()
    {
        ShowInTaskbar = true;
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        VisibilityStateChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void RequestExplicitExit()
    {
        _exitRequested = true;
        Close();
    }

    internal void OpenSettingsFromTray()
    {
        RestoreFromTray();
        if (IsChatFocused || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        ShowSettings(viewModel, RuntimeSettingsSection.General);
    }

    internal void OpenPendingDecisionsFromTray()
    {
        RestoreFromTray();
        if (IsChatFocused || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.ShowChat = true;
        viewModel.ShowPendingDecisions = true;
        if (viewModel.PendingDecisions.Count == 0)
        {
            return;
        }

        var pending = viewModel.PendingDecisions[0].Decision;
        if (!viewModel.OpenPendingDecisionCommand.CanExecute(pending))
        {
            return;
        }

        viewModel.OpenPendingDecisionCommand.Execute(pending);
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        if (_initialized || DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        _initialized = true;
        StartupFrame.Request(this);
        EnsureDeferredSurfaces(viewModel);
        Dispatcher.UIThread.Post(AttachChatSession, DispatcherPriority.ApplicationIdle);
        _monitor = Task.WhenAll(viewModel.MonitorAsync(_monitorCancellation.Token),
            viewModel.Browser.MonitorAsync(_monitorCancellation.Token), viewModel.MonitorChatAsync(_monitorCancellation.Token));
        viewModel.PropertyChanged += OnChatChanged;
        viewModel.Browser.ConnectionsRequested += OpenConnections;
        viewModel.RestartToUpdateRequested += OnRestartToUpdateRequested;
        viewModel.ExternalUpdateUriRequested += OnExternalUpdateUriRequested;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_readyToClose)
        {
            return;
        }

        if (!_exitRequested
            && args.CloseReason == WindowCloseReason.WindowClosing
            && CanHideToTray?.Invoke() == true)
        {
            args.Cancel = true;
            HideToTray();
            return;
        }

        args.Cancel = true;
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            ConfirmationOverlayHost.Dismiss();
            DialogHost.Dismiss();
            CloseChatImage();
            Hide();
            await _monitorCancellation.CancelAsync().ConfigureAwait(true);
            if (DataContext is WorkspaceViewModel viewModel)
            {
                viewModel.PrepareForWindowClose();
                if (_initialized)
                {
                    viewModel.PropertyChanged -= OnChatChanged;
                    viewModel.Browser.ConnectionsRequested -= OpenConnections;
                    viewModel.RestartToUpdateRequested -= OnRestartToUpdateRequested;
                    viewModel.ExternalUpdateUriRequested -= OnExternalUpdateUriRequested;
                }

                await viewModel.StopAsync().ConfigureAwait(true);
            }

            if (_monitor is not null)
            {
                await _monitor.ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException) when (_monitorCancellation.IsCancellationRequested)
        {
            // Closing cancels window-owned discovery, monitoring and commands.
        }
        catch (Exception exception) when (WorkspaceViewModel.IsRuntimeCheckFailure(exception))
        {
            Console.Error.WriteLine($"Desktop shutdown failed ({exception.GetType().Name}).");
        }
        finally
        {
            _monitorCancellation.Dispose();
            _readyToClose = true;
            Dispatcher.UIThread.Post(Close);
        }
    }

    private void WorkspaceSurfaceSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        viewModel.SetWorkspaceSurfaceWidth(args.NewSize.Width);
    }

    private void PaneSplitterDragStarted(object? sender, VectorEventArgs args)
    {
        (sender as Thumb)?.FindAncestorOfType<SplitView>()?.Classes.Add("resizing");
    }

    private void PaneSplitterDragDelta(object? sender, VectorEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel
            || (sender as Thumb)?.FindAncestorOfType<SplitView>() is not { } pane)
        {
            return;
        }

        if (pane.PanePlacement == SplitViewPanePlacement.Right)
        {
            viewModel.ResizeChat(-args.Vector.X);
        }
        else
        {
            viewModel.ResizeNavigation(args.Vector.X);
        }
    }

    private void PaneSplitterDragCompleted(object? sender, VectorEventArgs args)
    {
        (sender as Thumb)?.FindAncestorOfType<SplitView>()?.Classes.Remove("resizing");
    }
}