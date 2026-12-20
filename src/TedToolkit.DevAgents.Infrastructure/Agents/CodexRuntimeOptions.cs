namespace TedToolkit.DevAgents.Infrastructure.Agents;

public sealed record CodexRuntimeOptions(string Executable)
{
    internal IReadOnlyList<string> PrefixArguments { get; init; } = [];

    internal string? PassengerExecutableOverride { get; init; }
}