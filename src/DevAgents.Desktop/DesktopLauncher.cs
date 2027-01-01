// -----------------------------------------------------------------------
// <copyright file="DesktopLauncher.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;

using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DevAgents.Desktop;

public static partial class DesktopLauncher
{
    /// <summary>Cover desktop setup before the launcher takes over the UI thread.</summary>
    public static IDisposable BeginStartup()
    {
        return new UiWorkScope();
    }

    public static int Run(IServiceProvider provider, string[] args)
    {
        return Run(provider, args, null);
    }

    public static int Run(IServiceProvider provider, string[] args, ISingleInstanceLease? singleInstance)
    {
        // Cover appearance and lifetime setup as well as platform initialization.
        // The normal input turn releases this scope once the window opens.
        using var startup = new UiWorkScope();
        var appearance = provider.GetRequiredService<IAppearanceService>();
        TedToolkit.Localizations.LocalizationSettings.Culture = appearance.State.ResolvedCulture;
        var logger = provider.GetService<ILoggerFactory>()?.CreateLogger(typeof(DesktopLauncher).FullName!);
        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };

        // Only the application singletons can initialize off the UI thread. Join before
        // constructing any view models or releasing the provider on a startup failure.
        var services = Task.Run(() =>
        {
            // The first window depends on this short synchronous initialization.
            // Restore the worker's priority before returning it to the pool.
            using var work = new UiWorkScope();
            provider.GetRequiredService<IChatService>();
            provider.GetRequiredService<IRuntimeService>();

            // Read the same optional file-backed state the workspace consumes on first use.
            provider.GetService<IDesktopPreferenceService>();
            provider.GetService<IAgentActivityService>();
            provider.GetService<IApplicationUpdateService>();
        });
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        }
        finally
        {
            services.GetAwaiter().GetResult();
        }

        var viewModel = provider.GetRequiredService<WorkspaceViewModel>();
        DispatcherUnhandledExceptionEventHandler? uiExceptionHandler = null;
        if (logger is not null)
        {
            uiExceptionHandler = (_, eventArgs) => LogUnhandledUiException(logger, eventArgs.Exception);
            Dispatcher.UIThread.UnhandledException += uiExceptionHandler;
        }

        DesktopAppearanceApplier.Apply(Avalonia.Application.Current, appearance.State, viewModel.ShortcutOverrides);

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
            if (uiExceptionHandler is not null)
            {
                Dispatcher.UIThread.UnhandledException -= uiExceptionHandler;
            }

            tray.Dispose();
            lifetime.Shutdown();
        };

        mainWindow.Opened += RestorePriority;
        lifetime.MainWindow = mainWindow;
        return lifetime.Start(args);

        void RestorePriority(object? sender, EventArgs e)
        {
            mainWindow.Opened -= RestorePriority;
            Dispatcher.UIThread.Post(startup.Dispose, DispatcherPriority.Input);
        }
    }

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled UI dispatcher exception.")]
    private static partial void LogUnhandledUiException(ILogger logger, Exception exception);
}