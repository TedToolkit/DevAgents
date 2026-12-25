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
#if DEBUG
        var startupClock = System.Diagnostics.Stopwatch.StartNew();
#endif
        var appearance = provider.GetRequiredService<IAppearanceService>();
        var viewModel = provider.GetRequiredService<WorkspaceViewModel>();
#if DEBUG
        Console.Error.WriteLine($"[Startup] Services & ViewModel resolved in {startupClock.ElapsedMilliseconds} ms");
#endif
        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State);
#if DEBUG
        Console.Error.WriteLine($"[Startup] Avalonia & theme initialized at {startupClock.ElapsedMilliseconds} ms");
#endif

        var mainWindow = new MainWindow() { DataContext = viewModel, };
#if DEBUG
        using var demoCancellation = new CancellationTokenSource();
        mainWindow.Opened += (_, _) =>
        {
            Console.Error.WriteLine($"[Startup] MainWindow opened at {startupClock.ElapsedMilliseconds} ms");
            viewModel.StartDebugActivityDemo(demoCancellation.Token);
        };
#endif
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
#if DEBUG
            demoCancellation.Cancel();
#endif
            tray.Dispose();
            lifetime.Shutdown();
        };

        lifetime.MainWindow = mainWindow;
        return lifetime.Start(args);
    }
}