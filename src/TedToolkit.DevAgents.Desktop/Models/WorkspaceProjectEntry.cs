using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop.Models;

internal sealed record WorkspaceProjectEntry(string Name, string Group, string RelativePath, GitCheckout? Checkout,
    ProjectObservation? Project);