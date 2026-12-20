using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Application.Contracts;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents;

internal static class DevAgentsComposition
{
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