namespace TedToolkit.DevAgents.Application.Tasks;

public sealed record SourceRequirement(string Id, string Text, string? TargetBranch = null);