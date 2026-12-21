using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Desktop;

internal sealed record WorkspaceProjectEntry(string Name, string Group, string RelativePath, GitCheckout? Checkout,
    ProjectObservation? Project, RepositoryPlatform? Provider = null, string? Server = null, string? FullName = null,
    string? DisplayNameOverride = null)
{
    public string DisplayName
    {
        get
        {
            return DisplayNameOverride ?? Name;
        }
    }

    public string Tooltip
    {
        get
        {
            if (string.IsNullOrWhiteSpace(FullName))
            {
                return RelativePath;
            }

            var baseLabel = Provider == RepositoryPlatform.GitHub || string.IsNullOrWhiteSpace(Server)
                ? FullName
                : $"{Server}/{FullName}";
            if (RelativePath != "." && (DisplayNameOverride is not null
                    || !string.Equals(Path.GetFileName(RelativePath), Name, StringComparison.OrdinalIgnoreCase)))
            {
                return $"{baseLabel} · {RelativePath}";
            }

            return baseLabel;
        }
    }
}