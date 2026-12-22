// -----------------------------------------------------------------------
// <copyright file="DevAgentsComposition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Agents;
using TedToolkit.DevAgents.Infrastructure.Appearance;
using TedToolkit.DevAgents.Infrastructure.Workspaces;

namespace TedToolkit.DevAgents;

internal static class DevAgentsComposition
{
    public static ServiceProvider CreateDefault()
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var clientId = Environment.GetEnvironmentVariable("DEVAGENTS_GITHUB_OAUTH_CLIENT_ID");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents");
        return Create(
            new CodexRuntimeOptions(executable),
            new RuntimePreferenceStoreOptions(Path.Combine(root, "runtime.json")),
            appearance: new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json")),
            githubAuth: new(string.IsNullOrWhiteSpace(clientId) ? GitHubDeviceAuthOptions.DefaultClientId : clientId.Trim()));
    }

    public static ServiceProvider Create(
        CodexRuntimeOptions runtime,
        RuntimePreferenceStoreOptions preferences,
        TimeProvider? time = null,
        AppearancePreferenceStoreOptions? appearance = null, GitHubDeviceAuthOptions? githubAuth = null)
    {
        var appearanceOptions = appearance ?? new(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preferences.Path))!, "appearance.json"));
        var services = new ServiceCollection();
        services.AddSingleton(runtime);
        services.AddSingleton(preferences);
        services.AddSingleton(appearanceOptions);
        services.AddSingleton(githubAuth ?? new(GitHubDeviceAuthOptions.DefaultClientId));
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddLogging(ConfigureLogging);
        services.AddTedToolkitDevAgentsModule();
        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }

    internal static void ConfigureLogging(ILoggingBuilder logging)
    {
        logging.SetMinimumLevel(LogLevel.None);
        logging.AddFilter("TedToolkit.DevAgents", LogLevel.Information);
        logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.ColorBehavior = LoggerColorBehavior.Disabled;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff'Z' ";
        });
        logging.Services.Configure<ConsoleLoggerOptions>(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    }
}