// -----------------------------------------------------------------------
// <copyright file="SampleDesktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Agents;
using DevAgents.Application.Appearance;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Options;
using DevAgents.Application.Contracts.Services;
using DevAgents.Application.Runtimes;
using DevAgents.Infrastructure.Agents;
using DevAgents.Infrastructure.Desktop;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DevAgents.Samples;

internal sealed class SampleDesktop : IAppearancePreferenceStore, ISystemCultureProvider
{
    private AppearancePreference _preference = new();

    public CultureInfo CurrentUICulture
    {
        get
        {
            return CultureInfo.CurrentUICulture;
        }
    }

    public static ServiceProvider Create(IConfiguration configuration)
    {
        // Share the real runtime selection between the status bar and interactive Chat.
        var services = new ServiceCollection();
        services.AddLogging(DevAgentsComposition.ConfigureLogging);
        services.AddDevAgentsDesktopModule();
        services.AddSingleton<IAppearanceService>(_ =>
        {
            var settings = new SampleDesktop();
            return new AppearanceService(settings, settings);
        });
        var settings = configuration.GetSection(AgentRuntimeOptions.SECTION_NAME).Get<AgentRuntimeOptions>() ?? new();
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(settings));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(new CodexRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE")));
        services.AddSingleton(new GeminiRuntimeOptions(Environment.GetEnvironmentVariable("DEVAGENTS_GEMINI_EXECUTABLE")));
        services.AddSingleton<IAgentRuntime, CodexAgentRuntime>();
        services.AddSingleton<IAgentRuntime, GeminiAgentRuntime>();
        services.AddSingleton<IAgentRuntime, AcpAgentRuntime>();
        services.AddSingleton(new RuntimePreferenceStoreOptions(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "Debug", "runtime.json")));
        services.AddSingleton<IRuntimePreferenceStore, RuntimePreferenceStore>();
        services.AddSingleton<RuntimeService>();
        services.AddSingleton<IRuntimeService>(provider => provider.GetRequiredService<RuntimeService>());
        services.AddSingleton<IAgentExecutionGateway, AgentWorkflow>();
        services.AddSingleton<IChatDictationService, ChatDictationService>();
        services.AddSingleton<IChatService, SampleChat>();
        services.AddSingleton<SampleWorkspace>();
        services.AddSingleton<IWorkspaceService>(provider => provider.GetRequiredService<SampleWorkspace>());
        services.AddSingleton<ITaskService>(provider => provider.GetRequiredService<SampleWorkspace>());
        services.AddSingleton<IManagedIssueService>(provider => provider.GetRequiredService<SampleWorkspace>());
        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }

    public AppearancePreference Read()
    {
        return _preference;
    }

    public void Write(AppearancePreference preference)
    {
        _preference = preference;
    }
}