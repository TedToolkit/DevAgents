using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;

using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents;

internal static class DevAgentsComposition
{
    public static ServiceProvider CreateDefault()
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "runtime.json");
        return Create(new CodexRuntimeOptions(executable), new RuntimePreferenceStoreOptions(settings));
    }

    public static ServiceProvider Create(CodexRuntimeOptions runtime, RuntimePreferenceStoreOptions preferences, TimeProvider? time = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton(runtime);
        services.AddSingleton(preferences);
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddTedToolkitDevAgentsModule();
        return services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
    }
}