namespace TedToolkit.DevAgents.Application.Tasks;

internal sealed record TaskBranchContext(string Branch, string Revision, IReadOnlyDictionary<string, string> Guidance,
    string? Diagnostic = null);