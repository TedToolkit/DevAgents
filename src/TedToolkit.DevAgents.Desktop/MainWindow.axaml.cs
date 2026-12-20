using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop;

internal sealed partial class MainWindow : SukiWindow
{
    private readonly CancellationTokenSource _monitorCancellation = new();

    private Task? _monitor;

    private bool _closing;

    private bool _readyToClose;

    private RuntimeSettingsWindow? _settings;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closing += OnClosing;
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        _monitor = viewModel.MonitorAsync(_monitorCancellation.Token);
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_readyToClose)
        {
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
            await _monitorCancellation.CancelAsync().ConfigureAwait(true);
            if (DataContext is WorkspaceViewModel viewModel)
            {
                await viewModel.StopAsync().ConfigureAwait(true);
            }

            if (_monitor is not null)
            {
                await _monitor.ConfigureAwait(true);
            }
        }
        finally
        {
            _monitorCancellation.Dispose();
            _readyToClose = true;
            Dispatcher.UIThread.Post(Close);
        }
    }

    private void ExitClicked(object? sender, RoutedEventArgs args)
    {
        Close();
    }

    private async void OpenSettings(object? sender, RoutedEventArgs args)
    {
        if (_settings is { } existing)
        {
            existing.Activate();
            return;
        }

        var settings = new RuntimeSettingsWindow() { DataContext = DataContext, };
        _settings = settings;
        try
        {
            if (DataContext is WorkspaceViewModel viewModel)
            {
                _ = viewModel.CheckConnectionCommand.ExecuteAsync(null);
            }

            await settings.ShowDialog(this).ConfigureAwait(true);
        }
        finally
        {
            _settings = null;
        }
    }
}