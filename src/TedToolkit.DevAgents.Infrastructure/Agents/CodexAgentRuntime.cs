using System.ComponentModel;
using System.Text;
using System.Text.Json;

using JKToolKit.CodexSDK.AppServer;
using JKToolKit.CodexSDK.AppServer.Notifications;
using JKToolKit.CodexSDK.Exec;
using JKToolKit.CodexSDK.Models;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application;
using TedToolkit.DevAgents.Core;

namespace TedToolkit.DevAgents.Infrastructure.Agents;

[Singleton<IAgentRuntime>]
public sealed class CodexAgentRuntime(CodexRuntimeOptions options) : IAgentRuntime
{
    public async Task<AgentConnection> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        if (PassengerInstallation.Find() is null)
        {
            return new AgentConnection("unknown", "Passenger is required. Install it or set DEVAGENTS_PASSENGER_EXECUTABLE.", false);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var codex = await StartAsync(Environment.CurrentDirectory, timeout.Token).ConfigureAwait(false);
            await using var lifetime = codex.ConfigureAwait(false);
            return await ReadAccountAsync(codex, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            return new AgentConnection("unknown", exception.Message, false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AgentConnection("unknown", "The Codex connection timed out.", false);
        }
    }

    public async Task<AgentRunResult> RunReadOnlyAsync(
        AgentTask task,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var passenger = PassengerInstallation.Find()
            ?? throw new InvalidOperationException("Passenger is required. Install it before running agent tasks.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            return await ExecuteAsync(task, passenger, progress, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            throw new InvalidOperationException("The Codex or Passenger execution failed: " + exception.Message, exception);
        }
    }

    private async Task<AgentRunResult> ExecuteAsync(
        AgentTask task,
        string passenger,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var codex = await StartAsync(task.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        await using var codexLifetime = codex.ConfigureAwait(false);
        var account = await ReadAccountAsync(codex, cancellationToken).ConfigureAwait(false);
        if (!account.CanUseSubscription)
        {
            throw new InvalidOperationException("Sign in with ChatGPT in Codex before starting subscription tasks.");
        }

        var overrides = new CodexConfigOverridesBuilder().SetMcpServerStdio(
            name: "passenger",
            command: passenger,
            args: ["--mcp", PassengerInstallation.SelectWorkspace(task.WorkingDirectory),],
            required: true,
            enabledTools:
            [
                "workspace", "editor_text", "find_in_files", "find_symbol", "symbol_info", "definition",
                "usages", "outline", "hierarchy", "diagnostics", "dependencies", "clones",
            ]);
        var thread = await codex.StartThreadAsync(new ThreadStartOptions()
        {
            Cwd = task.WorkingDirectory,
            ApprovalPolicy = CodexApprovalPolicy.Never,
            Sandbox = CodexSandboxMode.ReadOnly,
            Config = overrides.Build(),
            DeveloperInstructions = "Use Passenger MCP for read-only repository inspection and C# semantic navigation.",
        }, cancellationToken).ConfigureAwait(false);

        var turn = await codex.StartTurnAsync(
            thread.Id, new TurnStartOptions() { Input = [TurnInputItem.Text(task.Prompt),], }, cancellationToken).ConfigureAwait(false);
        await using var turnLifetime = turn.ConfigureAwait(false);
        var output = new StringBuilder();
        var toolCalls = new List<AgentToolCall>();
        await foreach (var notification in turn.Events(cancellationToken).ConfigureAwait(false))
        {
            if (notification is AgentMessageDeltaNotification delta)
            {
                output.Append(delta.Delta);
                progress?.Report(delta.Delta);
            }

            if (notification is ItemCompletedNotification { ItemType: "mcpToolCall", } completedItem)
            {
                var item = completedItem.Item;
                toolCalls.Add(new AgentToolCall(
                    item.GetProperty("server").GetString() ?? "",
                    item.GetProperty("tool").GetString() ?? "",
                    item.GetProperty("status").GetString() ?? "unknown"));
            }
        }

        var completed = await turn.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new AgentRunResult(thread.Id, turn.TurnId, completed.Status ?? "unknown", output.ToString(), toolCalls);
    }

    private Task<CodexAppServerClient> StartAsync(string workingDirectory, in CancellationToken cancellationToken)
    {
        var launch = CodexLaunch.FromFileName(options.Executable)
            .WithArgs("app-server")
            .WithWorkingDirectory(workingDirectory)
            .WithEnvironment("OPENAI_API_KEY", "")
            .WithEnvironment("CODEX_API_KEY", "")
            .WithEnvironment("GITHUB_TOKEN", "")
            .WithEnvironment("GH_TOKEN", "")
            .WithEnvironment("GITLAB_TOKEN", "")
            .WithEnvironment("DEVAGENTS_GITHUB_TOKEN", "")
            .WithEnvironment("DEVAGENTS_GITLAB_TOKEN", "");
        return CodexAppServerClient.StartAsync(new CodexAppServerClientOptions()
        {
            Launch = launch,
            DefaultClientInfo = new("tedtoolkit_devagents", "TedToolkit DevAgents", "0.1.0"),
        }, cancellationToken);
    }

    private static async Task<AgentConnection> ReadAccountAsync(CodexAppServerClient codex, CancellationToken cancellationToken)
    {
        var account = await codex.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
        var authentication = account.AccountInfo?.Type ?? "signed-out";
        var detail = authentication == "chatgpt"
            ? "Passenger is installed. Codex is connected through your ChatGPT account."
            : "ChatGPT subscription authentication is required.";
        return new AgentConnection(authentication, detail, authentication == "chatgpt");
    }

    private static bool IsConnectionFailure(Exception exception)
    {
        return exception is InvalidOperationException or IOException or Win32Exception or JsonException
            or CodexAppServerDisconnectedException or CodexAppServerInitializeException or CodexAppServerRequestFailedException;
    }
}