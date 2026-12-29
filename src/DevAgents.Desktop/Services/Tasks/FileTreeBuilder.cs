// -----------------------------------------------------------------------
// <copyright file="FileTreeBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal static class FileTreeBuilder
{
    public static List<TNode> Build<TFile, TNode>(
        IEnumerable<TFile> files,
        Func<TFile, string> path,
        Func<string, string, List<TNode>, TNode> folderNode,
        Func<string, TFile, TNode> fileNode,
        StringComparer comparer)
    {
        ArgumentNullException.ThrowIfNull(files);

        var root = new TreeNode<TFile>("", "", comparer);
        foreach (var file in files)
        {
            var segments = path(file).Split('/', StringSplitOptions.RemoveEmptyEntries);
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
                    child = new(segments[i], pathSoFar, comparer);
                    current.Directories[segments[i]] = child;
                }

                current = child;
            }

            current.Files.Add((segments[^1], file));
        }

        return BuildChildren(root, folderNode, fileNode);
    }

    private static List<TNode> BuildChildren<TFile, TNode>(
        TreeNode<TFile> node,
        Func<string, string, List<TNode>, TNode> folderNode,
        Func<string, TFile, TNode> fileNode)
    {
        var result = new List<TNode>();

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

            var children = BuildChildren(current, folderNode, fileNode);
            result.Add(folderNode(compressedName, current.FullPath, children));
        }

        foreach (var (fileName, file) in node.Files.OrderBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase))
        {
            result.Add(fileNode(fileName, file));
        }

        return result;
    }

    private sealed class TreeNode<TFile>(string name, string fullPath, StringComparer comparer)
    {
        public string Name { get; } = name;

        public string FullPath { get; } = fullPath;

        public Dictionary<string, TreeNode<TFile>> Directories { get; } = new(comparer);

        public List<(string Name, TFile File)> Files { get; } = [];
    }
}