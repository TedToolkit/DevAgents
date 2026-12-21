using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Desktop.Prototype;

namespace TedToolkit.DevAgents.Desktop;

public static class DesktopLauncher
{
    public static int Run(IServiceProvider provider, string[] args)
    {
        if (args is ["--prototype"])
        {
            return RunDesktop(() => new PrototypeWorkspaceSession().CreateInitialWindow(), []);
        }

        var viewModel = provider.GetRequiredService<WorkspaceViewModel>();
        return RunDesktop(() => new MainWindow() { DataContext = viewModel, }, args);
    }

    private static int RunDesktop(Func<Window> createWindow, string[] args)
    {
        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnLastWindowClose,
        };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        lifetime.MainWindow = createWindow();
        return lifetime.Start(args);
    }
}