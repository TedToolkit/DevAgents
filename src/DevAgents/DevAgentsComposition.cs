// -----------------------------------------------------------------------
// <copyright file="DevAgentsComposition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Tasks;
using DevAgents.Desktop;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace DevAgents;

internal static class DevAgentsComposition
{
    public static ServiceProvider CreateDefault()
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var geminiExecutable = Environment.GetEnvironmentVariable("DEVAGENTS_GEMINI_EXECUTABLE");
        var clientId = Environment.GetEnvironmentVariable("DEVAGENTS_GITHUB_OAUTH_CLIENT_ID");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents");
        return Create(
            new CodexRuntimeOptions(executable),
            new RuntimePreferenceStoreOptions(Path.Combine(root, "runtime.json")),
            appearance: new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json")),
            githubAuth: new(string.IsNullOrWhiteSpace(clientId) ? GitHubDeviceAuthOptions.DEFAULT_CLIENT_ID : clientId.Trim()),
            gemini: new GeminiRuntimeOptions(geminiExecutable), previewTasks: true);
    }

    public static ServiceProvider Create(
        CodexRuntimeOptions runtime,
        RuntimePreferenceStoreOptions preferences,
        TimeProvider? time = null,
        AppearancePreferenceStoreOptions? appearance = null, GitHubDeviceAuthOptions? githubAuth = null,
        GeminiRuntimeOptions? gemini = null, bool previewTasks = false)
    {
        var appearanceOptions = appearance ?? new(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preferences.Path))!, "appearance.json"));
        var services = new ServiceCollection();
        services.AddSingleton(runtime);
        services.AddSingleton(gemini ?? new());
        services.AddSingleton(preferences);
        services.AddSingleton(appearanceOptions);
        services.AddSingleton(githubAuth ?? new(GitHubDeviceAuthOptions.DEFAULT_CLIENT_ID));
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddLogging(ConfigureLogging);
        services.AddDevAgentsModule();
        if (previewTasks)
        {
            services.AddSingleton<TaskPreviewStore>();
            services.AddSingleton<ITaskService, SampleTaskService>();
        }

        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }

    internal static void ConfigureLogging(ILoggingBuilder logging)
    {
        logging.SetMinimumLevel(LogLevel.None);
        logging.AddFilter("DevAgents", LogLevel.Information);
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