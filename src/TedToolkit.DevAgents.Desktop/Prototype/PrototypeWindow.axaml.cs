using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeWindow : SukiWindow
{
    private readonly DispatcherTimer _mergeTimer = new() { Interval = TimeSpan.FromSeconds(30), };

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
        _mergeTimer.Tick += OnMergeTimerTick;
        model.CheckPendingMerges();
        _mergeTimer.Start();
        AttachConversation();
    }

    private void OnMergeTimerTick(object? sender, EventArgs e)
    {
        _viewModel?.CheckPendingMerges();
    }

    private void OnCanvasPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(DependencyCanvas).Properties.IsLeftButtonPressed
            || (e.Source is Control control && (control is Button || control.FindAncestorOfType<Button>() is not null)))
        {
            return;
        }

        _canvasPointer = e.Pointer;
        _canvasOrigin = e.GetPosition(DependencyScroll);
        _canvasOffset = DependencyScroll.Offset;
        e.Pointer.Capture(DependencyCanvas);
        e.Handled = true;
    }

    private void OnCanvasMoved(object? sender, PointerEventArgs e)
    {
        if (_canvasPointer != e.Pointer)
        {
            return;
        }

        var delta = e.GetPosition(DependencyScroll) - _canvasOrigin;
        DependencyScroll.Offset = _canvasOffset - delta;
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

    private async void OnSettingsRequested(object? sender, EventArgs e)
    {
        if (_settingsWindow is not null || _viewModel?.Settings is not { } settings)
        {
            return;
        }

        var window = new PrototypeSettingsWindow() { DataContext = settings, Height = settings.IsProject ? 810 : 640, };
        _settingsWindow = window;
        try
        {
            await window.ShowDialog(this).ConfigureAwait(true);
        }
        finally
        {
            _settingsWindow = null;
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
        _mergeTimer.Stop();
        _mergeTimer.Tick -= OnMergeTimerTick;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.SettingsRequested -= OnSettingsRequested;
        }

        if (_conversation is null)
        {
            return;
        }

        _conversation.CollectionChanged -= OnConversationChanged;
    }
}