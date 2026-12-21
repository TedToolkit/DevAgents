using Microsoft.Extensions.DependencyInjection;

using TedToolkit.DevAgents.Application.Contracts.Dtos;
using TedToolkit.DevAgents.Application.Contracts.Services;
using TedToolkit.DevAgents.Desktop;
using TedToolkit.DevAgents.Infrastructure.Agents;

namespace TedToolkit.DevAgents;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var executable = Environment.GetEnvironmentVariable("DEVAGENTS_CODEX_EXECUTABLE");
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DevAgents", "runtime.json");
        using var provider = DevAgentsComposition.Create(new CodexRuntimeOptions(executable), new RuntimePreferenceStoreOptions(settings));
        if (args is ["--check-codex"])
        {
            return CheckCodexAsync(provider.GetRequiredService<IRuntimeService>()).GetAwaiter().GetResult();
        }

        if (args is ["--analyze", var workingDirectory, var prompt])
        {
            return AnalyzeAsync(provider.GetRequiredService<IAgentService>(), workingDirectory, prompt).GetAwaiter().GetResult();
        }

        if (args is ["--create-issue", var platform, var apiAddress, var project, var credential, var workspace, var objective])
        {
            return CreateIssueAsync(provider.GetRequiredService<IIssueService>(), platform, apiAddress, project, credential, workspace,
                objective).GetAwaiter().GetResult();
        }

        return DesktopLauncher.Run(provider, args);
    }

    private static async Task<int> CheckCodexAsync(IRuntimeService runtime)
    {
        var state = await runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        var snapshot = state.Snapshot;
        Console.WriteLine($"{snapshot.Runtime}: {snapshot.Connection}; Passenger: {snapshot.PassengerAvailable}; "
            + $"plan: {snapshot.Plan ?? "Unknown"}.");
        Console.WriteLine($"Selectable models: {snapshot.Models.Count}; usage: {snapshot.Usage.State}.");
        foreach (var window in snapshot.Usage.Windows)
        {
            var used = window.UsedPercent?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Unknown";
            var reset = window.ResetsAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "Unknown";
            Console.WriteLine($"{window.Name}: {used}% used; reset: {reset}.");
        }

        if (state.DispatchDiagnostic is { } diagnostic)
        {
            Console.WriteLine(diagnostic);
        }

        return snapshot.Connection == RuntimeConnection.Connected && snapshot.PassengerAvailable ? 0 : 1;
    }

    private static async Task<int> AnalyzeAsync(IAgentService workflow, string workingDirectory, string prompt)
    {
        try
        {
            var result = await workflow.AnalyzeAsync(workingDirectory, prompt, null, CancellationToken.None).ConfigureAwait(false);
            Console.WriteLine(result.FinalResponse);
            foreach (var call in result.ToolCalls)
            {
                Console.WriteLine($"MCP {call.Server}/{call.Tool}: {call.Status}");
            }

            Console.WriteLine($"{result.Runtime} · {result.ModelId ?? "Runtime default"} · Turn {result.RunId} {result.Status}.");
            if (result.Diagnostic is { } diagnostic)
            {
                Console.WriteLine(diagnostic);
            }

            return result.Status == AgentRunStatus.Completed && !result.IsPartial ? 0 : 1;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException
            or InvalidOperationException or OperationCanceledException)
        {
            await Console.Error.WriteLineAsync(exception.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static async Task<int> CreateIssueAsync(
        IIssueService workflow, string platform, string apiAddress, string project, string credential, string workspace,
        string objective)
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