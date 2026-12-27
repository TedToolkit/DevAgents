// -----------------------------------------------------------------------
// <copyright file="AcpProtocolModels.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevAgents.Infrastructure.Agents;

internal static class AcpProtocolModels
{
    internal static string? ReadString(in JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    internal sealed record JsonRpcRequest<TParams>(
        [property: JsonPropertyName("jsonrpc")] string JsonRpc,
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("method")] string Method,
        [property: JsonPropertyName("params")] TParams? Params);

    internal sealed record JsonRpcNotification<TParams>(
        [property: JsonPropertyName("jsonrpc")] string JsonRpc,
        [property: JsonPropertyName("method")] string Method,
        [property: JsonPropertyName("params")] TParams? Params);

    internal sealed record JsonRpcResponse<TResult>(
        [property: JsonPropertyName("jsonrpc")] string JsonRpc,
        [property: JsonPropertyName("id")] JsonElement Id,
        [property: JsonPropertyName("result")] TResult? Result = default,
        [property: JsonPropertyName("error")] JsonRpcError? Error = null);

    internal sealed record JsonRpcError(
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("message")] string Message);

    internal sealed record InitializeParams(
        [property: JsonPropertyName("protocolVersion")] int ProtocolVersion,
        [property: JsonPropertyName("clientCapabilities")] ClientCapabilities ClientCapabilities,
        [property: JsonPropertyName("clientInfo")] ClientInfo ClientInfo);

    internal sealed record ClientCapabilities(
        [property: JsonPropertyName("fs")] FsCapabilities Fs,
        [property: JsonPropertyName("terminal")] bool Terminal);

    internal sealed record FsCapabilities(
        [property: JsonPropertyName("readTextFile")] bool ReadTextFile,
        [property: JsonPropertyName("writeTextFile")] bool WriteTextFile);

    internal sealed record ClientInfo(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("version")] string Version);

    internal sealed record McpServerStdio(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("command")] string Command,
        [property: JsonPropertyName("args")] IReadOnlyList<string> Args);

    internal sealed record SessionNewParams(
        [property: JsonPropertyName("cwd")] string Cwd,
        [property: JsonPropertyName("mcpServers")] IReadOnlyList<McpServerStdio> McpServers);

    internal sealed record SessionLoadParams(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("cwd")] string Cwd,
        [property: JsonPropertyName("mcpServers")] IReadOnlyList<McpServerStdio> McpServers);

    internal sealed record SessionSetModelParams(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("modelId")] string ModelId);

    internal sealed record SessionPromptParams(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("prompt")] IReadOnlyList<PromptBlock> Prompt);

    internal sealed record PromptBlock(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string Text);

    internal sealed record SessionCancelParams(
        [property: JsonPropertyName("sessionId")] string SessionId);

    internal sealed record PermissionResponse(
        [property: JsonPropertyName("outcome")] PermissionOutcome Outcome);

    internal sealed record PermissionOutcome(
        [property: JsonPropertyName("outcome")] string Outcome,
        [property: JsonPropertyName("optionId")] string? OptionId = null);

    internal sealed record EmptyObject;
}