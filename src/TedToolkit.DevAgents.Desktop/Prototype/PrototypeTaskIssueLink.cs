namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeTaskIssueLink(PrototypeTask Task, PrototypeIssue Issue, string Coverage, string SourceRevision);