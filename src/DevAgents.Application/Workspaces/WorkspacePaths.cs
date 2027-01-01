// -----------------------------------------------------------------------
// <copyright file="WorkspacePaths.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Workspaces;

public static class WorkspacePaths
{
    public static void ValidateRelative(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (path == ".")
        {
            return;
        }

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
        var physicalRoot = ResolvePhysical(root);
        var physicalCheckout = ResolvePhysical(checkout);
        var relative = Path.GetRelativePath(physicalRoot, physicalCheckout).Replace('\\', '/');
        if (Resolve(physicalRoot, relative) != physicalCheckout)
        {
            throw new ArgumentException("The checkout resolves outside the workspace.", nameof(checkout));
        }

        return relative;
    }

    public static string Resolve(string root, string relative)
    {
        ValidateRelative(relative);
        var physicalRoot = ResolvePhysical(Path.GetFullPath(root));
        if (relative == ".")
        {
            return physicalRoot;
        }

        var current = physicalRoot;
        var prefix = Path.EndsInDirectorySeparator(physicalRoot) ? physicalRoot : physicalRoot + Path.DirectorySeparatorChar;
        foreach (var segment in relative.Split('/'))
        {
            current = ResolveSegment(current, segment);
            if (!current.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new ArgumentException("The checkout path resolves outside the workspace.", nameof(relative));
            }
        }

        return current;
    }

    private static string ResolveSegment(string physicalParent, string segment)
    {
        var entry = new DirectoryInfo(Path.Combine(physicalParent, segment));
        return entry.LinkTarget is null
            ? entry.FullName
            : ResolvePhysical((entry.ResolveLinkTarget(true) ?? throw new IOException("Checkout link could not resolve.")).FullName, 1);
    }

    public static bool SamePath(string? first, string? second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return false;
        }

        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return string.Equals(ResolvePhysical(Path.GetFullPath(first)), ResolvePhysical(Path.GetFullPath(second)), comparison);
    }

    internal static string NormalizeScopePath(string path)
    {
        return Path.TrimEndingDirectorySeparator(ResolvePhysical(Path.GetFullPath(path)));
    }

    private static string ResolvePhysical(string path, int depth = 0)
    {
        if (depth > 64)
        {
            throw new IOException("Too many checkout path links.");
        }

        var absolute = Path.GetFullPath(path);
        var root = Path.GetPathRoot(absolute)!;
        var current = root;
        foreach (var segment in absolute[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var entry = new DirectoryInfo(Path.Combine(current, segment));
            current = entry.LinkTarget is null
                ? entry.FullName
                : ResolvePhysical((entry.ResolveLinkTarget(true) ?? throw new IOException("Checkout link could not resolve.")).FullName,
                    depth + 1);
        }

        return current;
    }
}