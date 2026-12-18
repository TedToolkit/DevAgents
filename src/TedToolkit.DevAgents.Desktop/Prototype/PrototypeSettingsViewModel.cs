namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed record PrototypeSettingsViewModel(
    string Title, string Scope, PrototypeGuidance Guidance, string GuidanceSources, PrototypeProject Project, bool IsProject,
    PrototypeWorkspaceSettings Workspace, bool IsWorkspace = false);