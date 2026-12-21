// -----------------------------------------------------------------------
// <copyright file="DesktopLauncher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Desktop.Prototype.Services;
using TedToolkit.DevAgents.Desktop.Services;
using TedToolkit.DevAgents.Desktop.ViewModels;
using TedToolkit.DevAgents.Desktop.Views;

namespace TedToolkit.DevAgents.Desktop;

public static class DesktopLauncher
{
    public static int Run(IServiceProvider provider, string[] args)
    {
        if (args is ["--prototype"])
        {
#pragma warning disable CS0618
            return RunDesktop(() => new PrototypeWorkspaceSession().CreateInitialWindow(), []);
#pragma warning restore CS0618
        }

        var appearance = provider.GetRequiredService<IAppearanceService>();
        var viewModel = provider.GetRequiredService<WorkspaceViewModel>();
        return RunDesktop(() =>
        {
            DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State);
            return new MainWindow() { DataContext = viewModel, };
        }, args);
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