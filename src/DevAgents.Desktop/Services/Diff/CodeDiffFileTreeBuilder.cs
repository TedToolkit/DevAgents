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
        return FileTreeBuilder.Build<TaskDeliveryDiffFileItem, CodeDiffFileTreeItem>(
            files,
            file => file.Path,
            (name, path, children) => new(name, path, isDirectory: true, children: children),
            (fileName, file) => new(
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
                isBinary: file.IsBinary),
            StringComparer.OrdinalIgnoreCase);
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
}