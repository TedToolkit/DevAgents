using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Workspaces;

public sealed record WorkspaceDocument(WorkspaceManifest Manifest, string Revision);