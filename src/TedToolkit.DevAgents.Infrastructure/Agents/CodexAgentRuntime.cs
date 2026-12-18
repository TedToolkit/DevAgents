using System.ComponentModel;
using System.Text.Json;

using JKToolKit.CodexSDK.AppServer;
using JKToolKit.CodexSDK.AppServer.Notifications;
using JKToolKit.CodexSDK.Exec;
using JKToolKit.CodexSDK.Models;

using TedToolkit.DependencyInjection;
using TedToolkit.DevAgents.Application;

namespace TedToolkit.DevAgents.Infrastructure.Agents;

[Singleton<ICodexRuntime>]
public sealed class CodexAgentRuntime(CodexRuntimeOptions options) : ICodexRuntime
{
    public async Task<CodexChatGptAccountInfo> CheckConnectionAsync(CancellationToken cancellationToken)
    {
        if (PassengerInstallation.Find() is null)
        {
            throw new InvalidOperationException("Passenger is required. Install it or set DEVAGENTS_PASSENGER_EXECUTABLE.");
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
            throw new InvalidOperationException("The Codex or Passenger connection failed: " + exception.Message, exception);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The Codex connection timed out.");
        }
    }

    public async Task<CodexTurnResult> RunReadOnlyAsync(
        string workingDirectory,
        string prompt,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        JsonElement? outputSchema = null,
        string? credentialVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var passenger = PassengerInstallation.Find()
            ?? throw new InvalidOperationException("Passenger is required. Install it before running agent tasks.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            return await ExecuteAsync(workingDirectory, prompt, passenger, progress, outputSchema, credentialVariable, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (IsConnectionFailure(exception))
        {
            throw new InvalidOperationException("The Codex or Passenger execution failed: " + exception.Message, exception);
        }
    }

    private async Task<CodexTurnResult> ExecuteAsync(
        string workingDirectory,
        string prompt,
        string passenger,
        IProgress<string>? progress,
        JsonElement? outputSchema,
        string? credentialVariable,
        CancellationToken cancellationToken)
    {
        var codex = await StartAsync(workingDirectory, cancellationToken, credentialVariable).ConfigureAwait(false);
        await using var codexLifetime = codex.ConfigureAwait(false);
        await ReadAccountAsync(codex, cancellationToken).ConfigureAwait(false);

        var overrides = new CodexConfigOverridesBuilder().SetMcpServerStdio(
            name: "passenger",
            command: passenger,
            args: ["--mcp", PassengerInstallation.SelectWorkspace(workingDirectory),],
            required: true,
            enabledTools:
            [
                "workspace", "editor_text", "find_in_files", "find_symbol", "symbol_info", "definition",
                "usages", "outline", "hierarchy", "diagnostics", "dependencies", "clones",
            ]);
        var thread = await codex.StartThreadAsync(new ThreadStartOptions()
        {
            Cwd = workingDirectory,
            ApprovalPolicy = CodexApprovalPolicy.Never,
            Sandbox = CodexSandboxMode.ReadOnly,
            Config = overrides.Build(),
            DeveloperInstructions = "Use Passenger MCP for read-only repository inspection and C# semantic navigation.",
        }, cancellationToken).ConfigureAwait(false);

        var turn = await codex.StartTurnAsync(
            thread.Id, new TurnStartOptions() { Input = [TurnInputItem.Text(prompt),], OutputSchema = outputSchema, }, cancellationToken)
            .ConfigureAwait(false);
        await using var turnLifetime = turn.ConfigureAwait(false);
        if (progress is not null)
        {
            await foreach (var notification in turn.Events(cancellationToken).ConfigureAwait(false))
            {
                if (notification is AgentMessageDeltaNotification delta)
                {
                    progress.Report(delta.Delta);
                }
            }
        }

        return await turn.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<CodexAppServerClient> StartAsync(
        string workingDirectory, in CancellationToken cancellationToken, string? credentialVariable = null)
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
        if (!string.IsNullOrWhiteSpace(credentialVariable))
        {
            launch = launch.WithEnvironment(credentialVariable, "");
        }

        return CodexAppServerClient.StartAsync(new CodexAppServerClientOptions()
        {
            Launch = launch,
            DefaultClientInfo = new("tedtoolkit_devagents", "TedToolkit DevAgents", "0.1.0"),
        }, cancellationToken);
    }

    private static async Task<CodexChatGptAccountInfo> ReadAccountAsync(CodexAppServerClient codex, CancellationToken cancellationToken)
    {
        var account = await codex.ReadAccountAsync(cancellationToken).ConfigureAwait(false);
        return account.AccountInfo as CodexChatGptAccountInfo
            ?? throw new InvalidOperationException("ChatGPT subscription authentication is required.");
    }

    private static bool IsConnectionFailure(Exception exception)
    {
        return exception is InvalidOperationException or IOException or Win32Exception or JsonException
            or CodexAppServerDisconnectedException or CodexAppServerInitializeException or CodexAppServerRequestFailedException;
    }
}