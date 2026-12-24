// -----------------------------------------------------------------------
// <copyright file="DesktopLauncher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Prototype.Services;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Desktop;

public static class DesktopLauncher
{
    public static int Run(IServiceProvider provider, string[] args)
    {
        return Run(provider, args, null);
    }

    public static int Run(IServiceProvider provider, string[] args, ISingleInstanceLease? singleInstance)
    {
        if (args is ["--prototype"])
        {
#pragma warning disable CS0618
            return RunPrototypeDesktop(() => new PrototypeWorkspaceSession().CreateInitialWindow(), []);
#pragma warning restore CS0618
        }

        var appearance = provider.GetRequiredService<IAppearanceService>();
        var viewModel = provider.GetRequiredService<WorkspaceViewModel>();
        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State);

        var mainWindow = new MainWindow() { DataContext = viewModel, };
        using var tray = new DesktopTrayController(
            Avalonia.Application.Current,
            lifetime,
            mainWindow,
            viewModel,
            appearance,
            singleInstance);
        mainWindow.CanHideToTray = () => tray.IsTrayAvailable && viewModel.CloseToTray;
        if (!tray.IsTrayAvailable)
        {
            lifetime.ShutdownMode = ShutdownMode.OnLastWindowClose;
        }

        mainWindow.Closed += (_, _) =>
        {
            tray.Dispose();
            lifetime.Shutdown();
        };

        lifetime.MainWindow = mainWindow;
        return lifetime.Start(args);
    }

    private static int RunPrototypeDesktop(Func<Window> createWindow, string[] args)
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