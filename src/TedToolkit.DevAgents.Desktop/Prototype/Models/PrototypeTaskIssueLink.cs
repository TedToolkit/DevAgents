using TedToolkit.DevAgents.Desktop.Prototype.ViewModels;

namespace TedToolkit.DevAgents.Desktop.Prototype.Models;

internal sealed record PrototypeTaskIssueLink(PrototypeTask Task, PrototypeIssue Issue, string Coverage, string SourceRevision);