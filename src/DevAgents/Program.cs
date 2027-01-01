// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.CompilerServices;

using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Diagnostics;
using DevAgents.Application.EntryPoints;
using DevAgents.Desktop;
using DevAgents.Infrastructure.Updates;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DevAgents;

internal static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--veloapp-obsolete", ..] or ["--squirrel-obsolete", ..])
        {
            LeaveStartingFolder();
            return 0;
        }

        return Start(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Start(string[] args)
    {
        var version = args is ["--version"];
        var commandLine = version || CommandLineApplication.CanHandle(args);
        using var startup = commandLine ? null : DesktopLauncher.BeginStartup();
#if DEBUG
        if (commandLine)
#endif
        {
            WindowsInstallationHooks.RunStartupHooks(args);
        }

        using var provider = CreateProvider(commandLine);
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Program).FullName!);
        using var exceptionHook = AttachGlobalExceptionLogging(logger);
        LogStarting(logger, commandLine ? "CLI" : "Desktop");
        try
        {
            int exitCode;
            if (version)
            {
                Console.WriteLine(typeof(Program).Assembly.GetName().Version);
                exitCode = 0;
            }
            else if (commandLine)
            {
                exitCode = provider.GetRequiredService<CommandLineApplication>()
                    .RunAsync(args, Console.Out, Console.Error, CancellationToken.None)
                    .GetAwaiter().GetResult();
            }
            else
            {
#if DEBUG
                startup?.Dispose();
                exitCode = DesktopLauncher.Run(provider, args);
#else
                var singleInstance = provider.GetRequiredService<ISingleInstanceCoordinator>();
                using (var lease = singleInstance.TryAcquireOrActivate())
                {
                    startup?.Dispose();
                    if (!lease.IsPrimary)
                    {
                        LogActivatedExistingInstance(logger);
                        exitCode = 0;
                    }
                    else
                    {
                        exitCode = DesktopLauncher.Run(provider, args, lease);
                    }
                }

                provider.GetRequiredService<IApplicationUpdateService>().InstallPendingOnExit();
#endif
            }

            LogStopped(logger, exitCode == 0 ? LogLevel.Information : LogLevel.Warning, exitCode);
            return exitCode;
        }
        catch (Exception exception)
        {
            LogUnhandledFailure(logger, exception.GetType().Name);
            throw;
        }
    }

    private static void LeaveStartingFolder()
    {
        try
        {
            Environment.CurrentDirectory = Environment.GetFolderPath(
                Environment.SpecialFolder.UserProfile,
                Environment.SpecialFolderOption.DoNotVerify);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Environment.CurrentDirectory = Path.GetPathRoot(Environment.SystemDirectory) is { Length: > 0, } root
                ? root
                : "/";
        }
    }

    private static ServiceProvider CreateProvider(bool commandLine)
    {
        try
        {
            return commandLine ? DevAgentsComposition.CreateDefault() : DevAgentsComposition.CreateDesktop();
        }
        catch (Exception exception)
        {
            using var factory = LoggerFactory.Create(DevAgentsComposition.ConfigureLogging);
            LogUnhandledFailure(factory.CreateLogger(typeof(Program).FullName!), exception.GetType().Name);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting DevAgents in {Mode} mode.")]
    private static partial void LogStarting(ILogger logger, string mode);

    [LoggerMessage(Message = "DevAgents exited with code {ExitCode}.")]
    private static partial void LogStopped(ILogger logger, LogLevel level, int exitCode);

    [LoggerMessage(Level = LogLevel.Error, Message = "DevAgents terminated unexpectedly ({ExceptionType}).")]
    private static partial void LogUnhandledFailure(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Information, Message = "Activated existing DevAgents Desktop instance.")]
    private static partial void LogActivatedExistingInstance(ILogger logger);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled exception ({Source}, terminating={IsTerminating}): {Detail}")]
    private static partial void LogUnhandledExceptionDetail(ILogger logger, string source, bool isTerminating, string detail);

    private static GlobalExceptionHook AttachGlobalExceptionLogging(ILogger logger)
    {
        UnhandledExceptionEventHandler onUnhandled = (_, eventArgs) =>
        {
            var detail = eventArgs.ExceptionObject is Exception ex
                ? DiagnosticTextSanitizer.Sanitize(ex.ToString(), 16_384)
                : DiagnosticTextSanitizer.Sanitize(eventArgs.ExceptionObject?.ToString(), 4096);
            LogUnhandledExceptionDetail(logger, "AppDomain", eventArgs.IsTerminating, detail);
        };
        EventHandler<UnobservedTaskExceptionEventArgs> onUnobserved = (_, eventArgs) =>
        {
            var detail = DiagnosticTextSanitizer.Sanitize(eventArgs.Exception.ToString(), 16_384);
            LogUnhandledExceptionDetail(logger, "TaskScheduler", isTerminating: false, detail);
        };

        AppDomain.CurrentDomain.UnhandledException += onUnhandled;
        TaskScheduler.UnobservedTaskException += onUnobserved;
        return new(onUnhandled, onUnobserved);
    }

    private sealed class GlobalExceptionHook(
        UnhandledExceptionEventHandler onUnhandled,
        EventHandler<UnobservedTaskExceptionEventArgs> onUnobserved) : IDisposable
    {
        public void Dispose()
        {
            AppDomain.CurrentDomain.UnhandledException -= onUnhandled;
            TaskScheduler.UnobservedTaskException -= onUnobserved;
        }
    }
}