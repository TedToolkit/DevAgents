using Avalonia.Controls;
using Avalonia.Interactivity;

using TedToolkit.DevAgents.Desktop.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Views;

internal sealed partial class RuntimeSettingsView : UserControl
{
    public event EventHandler? CloseRequested;

    public RuntimeSettingsView()
    {
        InitializeComponent();
    }

    private void CloseClicked(object? sender, RoutedEventArgs args)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}