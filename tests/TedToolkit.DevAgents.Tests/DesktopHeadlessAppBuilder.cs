using Avalonia;
using Avalonia.Headless;

using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents.Tests;

internal static class DesktopHeadlessAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
    }
}