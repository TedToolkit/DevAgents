using System.Text.Json;

using JKToolKit.CodexSDK.AppServer;

namespace TedToolkit.DevAgents.Application;

public interface ICodexRuntime
{
    Task<CodexChatGptAccountInfo> CheckConnectionAsync(CancellationToken cancellationToken);

    Task<CodexTurnResult> RunReadOnlyAsync(
        string workingDirectory,
        string prompt,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        JsonElement? outputSchema = null,
        string? credentialVariable = null);
}