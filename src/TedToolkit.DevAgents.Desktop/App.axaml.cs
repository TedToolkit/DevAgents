using Avalonia;
using Avalonia.Markup.Xaml;

namespace TedToolkit.DevAgents.Desktop;

internal sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        DesktopLocalizationResources.Apply(this);
    }
}