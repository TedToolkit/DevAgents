using Avalonia.Interactivity;

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop;

internal sealed partial class MainWindow : SukiWindow
{
    private readonly CancellationTokenSource _monitorCancellation = new();

    private Task? _monitor;

    private RuntimeSettingsWindow? _settings;

    public MainWindow()
    {
        InitializeComponent();
        Opened += OnOpened;
        Closed += OnClosed;
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        if (DataContext is not WorkspaceViewModel viewModel)
        {
            return;
        }

        _monitor = viewModel.MonitorAsync(_monitorCancellation.Token);
    }

    private async void OnClosed(object? sender, EventArgs args)
    {
        _monitorCancellation.Cancel();
        try
        {
            if (_monitor is not null)
            {
                await _monitor.ConfigureAwait(true);
            }
        }
        finally
        {
            _monitorCancellation.Dispose();
        }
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