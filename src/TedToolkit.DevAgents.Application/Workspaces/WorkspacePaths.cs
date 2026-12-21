namespace TedToolkit.DevAgents.Application.Workspaces;

public static class WorkspacePaths
{
    public static void ValidateRelative(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!path.Contains('\\', StringComparison.Ordinal) && !path.Contains(':', StringComparison.Ordinal)
            && !path.StartsWith('/', StringComparison.Ordinal)
            && path.Split('/').All(segment => segment is not ("" or "." or "..") && segment.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && segment.IndexOfAny(['"', '<', '>', '|', '?', '*',]) < 0
                && !segment.EndsWith('.', StringComparison.Ordinal) && !segment.EndsWith(' ', StringComparison.Ordinal)))
        {
            return;
        }

        throw new ArgumentException("The checkout path must be a portable relative path within the workspace.", nameof(path));
    }

    public static string GetRelative(string root, string checkout)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(checkout)).Replace('\\', '/');
        Resolve(root, relative);
        return relative;
    }

    public static string Resolve(string root, string relative)
    {
        ValidateRelative(relative);
        var physicalRoot = ResolveExisting(new DirectoryInfo(Path.GetFullPath(root)));
        var current = physicalRoot;
        var prefix = Path.EndsInDirectorySeparator(physicalRoot) ? physicalRoot : physicalRoot + Path.DirectorySeparatorChar;
        foreach (var segment in relative.Split('/'))
        {
            current = ResolveExisting(new DirectoryInfo(Path.Combine(current, segment)));
            if (!current.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new ArgumentException("The checkout path resolves outside the workspace.", nameof(relative));
            }
        }

        return current;
    }

    private static string ResolveExisting(DirectoryInfo directory)
    {
        return directory.LinkTarget is null
            ? directory.FullName
            : (directory.ResolveLinkTarget(true) ?? throw new IOException("The checkout link cannot be resolved.")).FullName;
    }
}