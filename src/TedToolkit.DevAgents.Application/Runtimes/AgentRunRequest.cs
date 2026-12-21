using System.Text.Json;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Runtimes;

public sealed record AgentRunRequest(
    string WorkingDirectory, string Prompt, RuntimePreference Preference, string AccountKey, bool IsInteractive,
    JsonElement? OutputSchema = null, string? CredentialVariable = null);