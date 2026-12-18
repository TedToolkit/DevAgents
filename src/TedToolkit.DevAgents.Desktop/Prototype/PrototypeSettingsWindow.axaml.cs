using Avalonia.Interactivity;

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeSettingsWindow : SukiWindow
{
    public PrototypeSettingsWindow()
    {
        InitializeComponent();
    }

    private void OnDone(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}