namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record RuntimePreference(RuntimeKind Runtime = RuntimeKind.Codex, string? ModelId = null, string? ReasoningEffort = null);