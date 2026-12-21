// -----------------------------------------------------------------------
// <copyright file="Program.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using TedToolkit.DevAgents.Application.EntryPoints;
using TedToolkit.DevAgents.Desktop;

namespace TedToolkit.DevAgents;

internal static partial class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        using var provider = CreateProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Program).FullName!);
        var version = args is ["--version"];
        var commandLine = version || CommandLineApplication.CanHandle(args);
        LogStarting(logger, commandLine ? "CLI" : "Desktop");
        try
        {
            int exitCode;
            if (version)
            {
                Console.WriteLine(typeof(Program).Assembly.GetName().Version);
                exitCode = 0;
            }
            else
            {
                exitCode = commandLine
                    ? provider.GetRequiredService<CommandLineApplication>()
                        .RunAsync(args, Console.Out, Console.Error, CancellationToken.None)
                        .GetAwaiter().GetResult()
                    : DesktopLauncher.Run(provider, args);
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

    private static ServiceProvider CreateProvider()
    {
        try
        {
            return DevAgentsComposition.CreateDefault();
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
}