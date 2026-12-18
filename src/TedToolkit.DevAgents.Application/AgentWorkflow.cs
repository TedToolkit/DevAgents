using System.Text.Json;

using JKToolKit.CodexSDK.AppServer;

using TedToolkit.DependencyInjection;

namespace TedToolkit.DevAgents.Application;

[Singleton]
public sealed class AgentWorkflow(ICodexRuntime runtime)
{
    public Task<CodexChatGptAccountInfo> CheckConnectionAsync(in CancellationToken cancellationToken)
    {
        return runtime.CheckConnectionAsync(cancellationToken);
    }

    public Task<CodexTurnResult> AnalyzeAsync(
        string workingDirectory,
        string prompt,
        IProgress<string>? progress,
        in CancellationToken cancellationToken,
        JsonElement? outputSchema = null,
        string? credentialVariable = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        var fullPath = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("The selected workspace does not exist.");
        }

        return runtime.RunReadOnlyAsync(fullPath, prompt, progress, cancellationToken, outputSchema, credentialVariable);
    }
}