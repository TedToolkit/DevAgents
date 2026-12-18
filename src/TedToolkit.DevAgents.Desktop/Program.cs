using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

using JKToolKit.CodexSDK.AppServer.ThreadRead;

using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Desktop.Prototype;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--prototype"])
        {
            return RunDesktop(() => new PrototypeWindow() { DataContext = new PrototypeViewModel(), }, []);
        }

        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE") ?? "codex";
        var services = new ServiceCollection();
        services.AddSingleton(new CodexRuntimeOptions(executable));
        services.AddTedToolkitDevAgentsDesktopModule();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions() { ValidateOnBuild = true, ValidateScopes = true, });
        var workflow = provider.GetRequiredService<AgentWorkflow>();
        if (args is ["--check-codex"])
        {
            return CheckCodexAsync(workflow).GetAwaiter().GetResult();
        }

        if (args is ["--analyze", var workingDirectory, var prompt])
        {
            return AnalyzeAsync(workflow, workingDirectory, prompt).GetAwaiter().GetResult();
        }

        if (args is ["--create-issue", var platform, var apiAddress, var project, var credential, var workspace, var objective])
        {
            var issues = provider.GetRequiredService<IssueWorkflow>();
            return CreateIssueAsync(issues, platform, apiAddress, project, credential, workspace, objective).GetAwaiter().GetResult();
        }

        return RunDesktop(() => new MainWindow() { DataContext = provider.GetRequiredService<WorkspaceViewModel>(), }, args);
    }

    private static int RunDesktop(Func<Window> createWindow, string[] args)
    {
        using var lifetime = new ClassicDesktopStyleApplicationLifetime()
        {
            Args = args,
            ShutdownMode = ShutdownMode.OnLastWindowClose,
        };
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithLifetime(lifetime);
        lifetime.MainWindow = createWindow();
        return lifetime.Start(args);
    }

    private static async Task<int> CheckCodexAsync(AgentWorkflow workflow)
    {
        try
        {
            var connection = await workflow.CheckConnectionAsync(CancellationToken.None).ConfigureAwait(false);
            Console.WriteLine($"{connection.Type}: Passenger and Codex subscription authentication are available.");
            return 0;
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> AnalyzeAsync(AgentWorkflow workflow, string workingDirectory, string prompt)
    {
        var result = await workflow.AnalyzeAsync(workingDirectory, prompt, null, CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(result.FinalResponse);
        foreach (var call in result.Items.OfType<CodexThreadItemMcpToolCall>())
        {
            Console.WriteLine($"MCP {call.Server}/{call.Tool}: {call.Status}");
        }

        Console.WriteLine($"Turn {result.TurnId} {result.Status}.");
        return result.Status == "completed" ? 0 : 1;
    }

    private static async Task<int> CreateIssueAsync(
        IssueWorkflow workflow, string platform, string apiAddress, string project,
        string credential, string workspace, string objective)
    {
        try
        {
            var repository = new RepositoryReference(Enum.Parse<RepositoryPlatform>(platform, true),
                new Uri(apiAddress, UriKind.Absolute), project, credential);
            var result = await workflow.CreateAsync(repository, workspace, objective, CancellationToken.None).ConfigureAwait(false);
            Console.WriteLine($"{(result.Created ? "Created" : "Reused")} #{result.Issue.Number}: {result.Issue.Title}");
            Console.WriteLine(result.Issue.WebUrl);
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or UriFormatException or HttpRequestException
            or InvalidOperationException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 1;
        }
    }
}