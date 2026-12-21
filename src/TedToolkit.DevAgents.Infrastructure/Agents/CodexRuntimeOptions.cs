namespace TedToolkit.DevAgents.Infrastructure.Agents;

public sealed record CodexRuntimeOptions(string? Executable = null)
{
    internal IReadOnlyList<string> PrefixArguments { get; init; } = [];

    internal string? PassengerExecutableOverride { get; init; }
}