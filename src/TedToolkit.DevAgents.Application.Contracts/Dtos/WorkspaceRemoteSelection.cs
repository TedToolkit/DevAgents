namespace TedToolkit.DevAgents.Application.Contracts.Dtos;

public sealed record WorkspaceRemoteSelection(string Root, string RelativePath, string RemoteName, string FullName);