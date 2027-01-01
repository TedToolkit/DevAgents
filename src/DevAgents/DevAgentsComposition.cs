// -----------------------------------------------------------------------
// <copyright file="DevAgentsComposition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Reflection;

using DevAgents.Application;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Tasks;
using DevAgents.Application.Updates;
#if IMGUI_HOST
using DevAgents.ImGui;
#else
using DevAgents.Desktop;
#endif
using DevAgents.Infrastructure.Activity;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Desktop;
using DevAgents.Infrastructure.Diagnostics;
using DevAgents.Infrastructure.Notifications;
using DevAgents.Infrastructure.Workspaces;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;

namespace DevAgents;

internal static class DevAgentsComposition
{
    public static ServiceProvider CreateDesktop()
    {
#if DEBUG
        return Samples.SampleDesktop.Create();
#else
        return CreateDefault();
#endif
    }

    public static ServiceProvider CreateDefault()
    {
        return CreateDefault(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents"));
    }

#if DEBUG
    internal static ServiceProvider CreateDefault(string root, Action<IServiceCollection>? configure = null)
#else
    private static ServiceProvider CreateDefault(string root)
#endif
    {
        var configuration = LoadConfiguration();
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var geminiExecutable = Environment.GetEnvironmentVariable("DEVAGENTS_GEMINI_EXECUTABLE");
        var clientId = Environment.GetEnvironmentVariable("DEVAGENTS_GITHUB_OAUTH_CLIENT_ID");
        var feedOverride = Environment.GetEnvironmentVariable("DEVAGENTS_UPDATE_RELEASES_URL");
        var feedUri = Uri.TryCreate(feedOverride, UriKind.Absolute, out var customFeed)
            && (string.Equals(customFeed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || (string.Equals(customFeed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && customFeed.IsLoopback))
            ? customFeed
            : UpdateFeedOptions.DefaultReleasesApiUri;
        var updateSettings = configuration.GetSection(UpdateServiceOptions.SECTION_NAME).Get<UpdateServiceOptions>() ?? new();
#if DEBUG
        const bool validate = true;
#else
        const bool validate = false;
#endif
        return Create(
            new CodexRuntimeOptions(executable),
            new RuntimePreferenceStoreOptions(Path.Combine(root, "runtime.json")),
            appearance: new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json")),
            githubAuth: new(string.IsNullOrWhiteSpace(clientId) ? GitHubDeviceAuthOptions.DEFAULT_CLIENT_ID : clientId.Trim()),
            gemini: new GeminiRuntimeOptions(geminiExecutable),
            updates: UpdateFeedOptions.FromSettings(feedUri, UpdateFeedOptions.DefaultReleasesPageUri, ReadApplicationVersion(),
                root, updateSettings),
            configuration: configuration,
#if DEBUG
            configure: configure,
#endif
            previewTasks: false, enableFileLogging: true, validateOnBuild: validate);
    }

    public static ServiceProvider Create(
        CodexRuntimeOptions runtime,
        RuntimePreferenceStoreOptions preferences,
        TimeProvider? time = null,
        AppearancePreferenceStoreOptions? appearance = null, GitHubDeviceAuthOptions? githubAuth = null,
        GeminiRuntimeOptions? gemini = null, UpdateFeedOptions? updates = null, IConfiguration? configuration = null,
#if DEBUG
        Action<IServiceCollection>? configure = null,
#endif
        bool previewTasks = false, bool enableFileLogging = false, bool validateOnBuild = true)
    {
        var stateRoot = Path.GetDirectoryName(Path.GetFullPath(preferences.Path))!;
        var config = configuration ?? new ConfigurationBuilder().Build();
        var appearanceOptions = appearance ?? new(Path.Combine(stateRoot, "appearance.json"));
        var updateOptions = updates ?? UpdateFeedOptions.FromSettings(
            UpdateFeedOptions.DefaultReleasesApiUri,
            UpdateFeedOptions.DefaultReleasesPageUri,
            ReadApplicationVersion(),
            stateRoot,
            config.GetSection(UpdateServiceOptions.SECTION_NAME).Get<UpdateServiceOptions>() ?? new());
        var services = new ServiceCollection();
        services.AddOptions();
        services.Configure<UpdateServiceOptions>(config.GetSection(UpdateServiceOptions.SECTION_NAME));
        services.Configure<WorkspaceServiceOptions>(config.GetSection(WorkspaceServiceOptions.SECTION_NAME));
        services.Configure<ProviderClientOptions>(config.GetSection(ProviderClientOptions.SECTION_NAME));
        services.Configure<AgentRuntimeOptions>(config.GetSection(AgentRuntimeOptions.SECTION_NAME));
        services.Configure<FileLockOptions>(config.GetSection(FileLockOptions.SECTION_NAME));
        services.AddSingleton(runtime);
        services.AddSingleton(gemini ?? new());
        services.AddSingleton(preferences);
        services.AddSingleton(appearanceOptions);
        var version = updates?.CurrentVersion ?? ReadApplicationVersion();
        services.AddSingleton(new DesktopPreferenceStoreOptions(Path.Combine(stateRoot, "desktop.json")));
        services.AddSingleton(new AgentActivityStoreOptions(Path.Combine(stateRoot, "activity.json")));
        services.AddSingleton(new NotificationSettingsStoreOptions(Path.Combine(stateRoot, "notifications.json")));
        services.AddSingleton(new DiagnosticsStoreOptions(
            Path.Combine(stateRoot, "logs"),
            Path.Combine(stateRoot, "diagnostics"),
            version));
        services.AddSingleton(new SingleInstanceOptions(stateRoot));
        services.AddSingleton(githubAuth ?? new(GitHubDeviceAuthOptions.DEFAULT_CLIENT_ID));
        services.AddSingleton(updateOptions);
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddLogging(logging =>
        {
            ConfigureLogging(logging);
            if (!enableFileLogging)
            {
                return;
            }

            logging.AddProvider(new FileLoggerProvider(Path.Combine(stateRoot, "logs")));
        });
#if IMGUI_HOST
        services.AddDevAgentsImGuiHostModule();
        services.AddSingleton(sp => sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<AgentRuntimeOptions>>().Value);
        services.AddImGuiDesktop();
#else
        services.AddDevAgentsModule();
#endif
#if DEBUG
        configure?.Invoke(services);
#endif

        if (previewTasks)
        {
            services.AddSingleton<TaskPreviewStore>();
            services.AddSingleton<ITaskService, SampleTaskService>();
        }

        return services.BuildServiceProvider(new ServiceProviderOptions()
        {
            ValidateOnBuild = validateOnBuild,
            ValidateScopes = validateOnBuild,
        });
    }

    private static IConfigurationRoot LoadConfiguration()
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory);
        Stream? embeddedStream = null;
        var assembly = typeof(DevAgentsComposition).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith("appsettings.json", StringComparison.Ordinal));
        if (resourceName is not null)
        {
            embeddedStream = assembly.GetManifestResourceStream(resourceName);
            if (embeddedStream is not null)
            {
                builder.AddJsonStream(embeddedStream);
            }
        }

        using (embeddedStream)
        {
            return builder
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
                .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
                .AddEnvironmentVariables("DEVAGENTS__")
                .Build();
        }
    }

    private static string ReadApplicationVersion()
    {
        var informational = typeof(DevAgentsComposition).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            return informational.Split('+', 2)[0];
        }

        return typeof(DevAgentsComposition).Assembly.GetName().Version?.ToString() ?? "0.1.0";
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