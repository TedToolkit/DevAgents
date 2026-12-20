namespace TedToolkit.DevAgents.Application.Contracts;

public sealed record RuntimeModel(
    string Id, string DisplayName, IReadOnlyList<string> ReasoningEfforts, string? DefaultReasoningEffort, bool IsDefault);