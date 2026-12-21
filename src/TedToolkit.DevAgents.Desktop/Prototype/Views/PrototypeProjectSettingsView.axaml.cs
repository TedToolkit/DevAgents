using System.Diagnostics.CodeAnalysis;

using Avalonia.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype.Views;

[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes", Justification = "Created by Avalonia XAML.")]
internal sealed partial class PrototypeProjectSettingsView : UserControl
{
    public PrototypeProjectSettingsView()
    {
        InitializeComponent();
    }
}