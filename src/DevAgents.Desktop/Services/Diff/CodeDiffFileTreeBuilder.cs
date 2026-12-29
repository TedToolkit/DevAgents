// -----------------------------------------------------------------------
// <copyright file="CodeDiffFileTreeBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal static class CodeDiffFileTreeBuilder
{
    public static List<CodeDiffFileTreeItem> Build(IEnumerable<TaskDeliveryDiffFileItem> files)
    {
        ArgumentNullException.ThrowIfNull(files);

        var root = new TreeNode("", "");
        foreach (var file in files)
        {
            var segments = file.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var current = root;
            var pathSoFar = "";
            for (var i = 0; i < segments.Length - 1; i++)
            {
                pathSoFar = string.IsNullOrEmpty(pathSoFar) ? segments[i] : $"{pathSoFar}/{segments[i]}";
                if (!current.Directories.TryGetValue(segments[i], out var child))
                {
                    child = new(segments[i], pathSoFar);
                    current.Directories[segments[i]] = child;
                }

                current = child;
            }

            current.Files.Add((segments[^1], file));
        }

        return BuildChildren(root);
    }

    public static CodeDiffFileTreeItem? FindFileNode(IEnumerable<CodeDiffFileTreeItem> nodes, string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        foreach (var node in nodes)
        {
            if (node.IsFile && string.Equals(node.FullPath, filePath, StringComparison.Ordinal))
            {
                return node;
            }

            if (node.Children.Count > 0 && FindFileNode(node.Children, filePath) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static void SyncFileNode(IEnumerable<CodeDiffFileTreeItem> nodes, TaskDeliveryDiffFileItem file)
    {
        if (FindFileNode(nodes, file.Path) is not { } node)
        {
            return;
        }

        node.SyncFromFile();
    }

    private static List<CodeDiffFileTreeItem> BuildChildren(TreeNode node)
    {
        var result = new List<CodeDiffFileTreeItem>();

        foreach (var (_, dir) in node.Directories.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            var compressedName = dir.Name;
            var current = dir;
            while (current.Directories.Count == 1 && current.Files.Count == 0)
            {
                var onlyChild = current.Directories.First().Value;
                compressedName = $"{compressedName}/{onlyChild.Name}";
                current = onlyChild;
            }

            var children = BuildChildren(current);
            result.Add(new CodeDiffFileTreeItem(
                compressedName,
                current.FullPath,
                isDirectory: true,
                children: children));
        }

        foreach (var (fileName, file) in node.Files.OrderBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase))
        {
            result.Add(new CodeDiffFileTreeItem(
                fileName,
                file.Path,
                isDirectory: false,
                file: file,
                statusBadge: file.StatusBadge,
                statusBrush: file.StatusBrush,
                insertionsText: file.InsertionsText,
                deletionsText: file.DeletionsText,
                findingCount: file.FindingCount,
                openThreadCount: file.OpenThreadCount,
                isViewed: file.IsViewed,
                isBinary: file.IsBinary));
        }

        return result;
    }

    private sealed class TreeNode(string name, string fullPath)
    {
        public string Name { get; } = name;

        public string FullPath { get; } = fullPath;

        public Dictionary<string, TreeNode> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<(string Name, TaskDeliveryDiffFileItem File)> Files { get; } = [];
    }
}