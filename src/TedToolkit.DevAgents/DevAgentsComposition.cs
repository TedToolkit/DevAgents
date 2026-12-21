// -----------------------------------------------------------------------
// <copyright file="DevAgentsComposition.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Agents;
using TedToolkit.DevAgents.Infrastructure.Appearance;

namespace TedToolkit.DevAgents;

internal static class DevAgentsComposition
{
    public static ServiceProvider CreateDefault()
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents");
        return Create(
            new CodexRuntimeOptions(executable),
            new RuntimePreferenceStoreOptions(Path.Combine(root, "runtime.json")),
            appearance: new AppearancePreferenceStoreOptions(Path.Combine(root, "appearance.json")));
    }

    public static ServiceProvider Create(
        CodexRuntimeOptions runtime,
        RuntimePreferenceStoreOptions preferences,
        TimeProvider? time = null,
        AppearancePreferenceStoreOptions? appearance = null)
    {
        var appearanceOptions = appearance ?? new(
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preferences.Path))!, "appearance.json"));
        var services = new ServiceCollection();
        services.AddSingleton(runtime);
        services.AddSingleton(preferences);
        services.AddSingleton(appearanceOptions);
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddTedToolkitDevAgentsModule();
        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }
}