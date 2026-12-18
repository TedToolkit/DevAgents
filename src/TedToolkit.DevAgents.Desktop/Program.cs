using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Core;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE") ?? "codex";
        var services = new ServiceCollection();
        services.AddSingleton(new CodexRuntimeOptions(executable));
        services.AddSingleton(_ =>
        {
            var handler = new HttpClientHandler() { AllowAutoRedirect = false, CheckCertificateRevocationList = true, };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30), };
        });
        services.AddTedToolkitDevAgentsDesktopModule();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
        var workflow = provider.GetRequiredService<AgentWorkflow>();
        if (args is ["--check-codex"])
        {
            return CheckCodexAsync(workflow).GetAwaiter().GetResult();
        }

        if (args is ["--analyze", var workingDirectory, var prompt])
        {
            return AnalyzeAsync(workflow, new AgentTask(workingDirectory, prompt)).GetAwaiter().GetResult();
        }

        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnLastWindowClose,
        };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        lifetime.MainWindow = new MainWindow() { DataContext = provider.GetRequiredService<WorkspaceViewModel>(), };
        return lifetime.Start(args);
    }

    private static async Task<int> CheckCodexAsync(AgentWorkflow workflow)
    {
        var connection = await workflow.CheckConnectionAsync(CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine($"{connection.Authentication}: {connection.Detail}");
        return connection.CanUseSubscription ? 0 : 1;
    }

    private static async Task<int> AnalyzeAsync(AgentWorkflow workflow, AgentTask task)
    {
        var result = await workflow.AnalyzeAsync(task, null, CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(result.Output);
        foreach (var call in result.ToolCalls)
        {
            Console.WriteLine($"MCP {call.Server}/{call.Tool}: {call.Status}");
        }

        Console.WriteLine($"Turn {result.TurnId} {result.Status}.");
        return result.IsCompleted ? 0 : 1;
    }
}