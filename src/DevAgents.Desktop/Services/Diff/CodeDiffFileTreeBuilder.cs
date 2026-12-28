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
    public static List<CodeDiffFileTreeItem> Build(
        IEnumerable<TaskDeliveryDiffFileItem> files,
        string? selectedPath = null)
    {
        ArgumentNullException.ThrowIfNull(files);

        var items = new List<CodeDiffFileTreeItem>();
        var emittedDirectories = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in files.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase))
        {
            var segments = file.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var currentDir = "";
            for (var i = 0; i < segments.Length - 1; i++)
            {
                currentDir = string.IsNullOrEmpty(currentDir) ? segments[i] : $"{currentDir}/{segments[i]}";
                if (emittedDirectories.Add(currentDir))
                {
                    items.Add(new CodeDiffFileTreeItem(
                        segments[i],
                        currentDir,
                        isDirectory: true,
                        depth: i));
                }
            }

            var leafName = segments[^1];
            var treeItem = new CodeDiffFileTreeItem(
                leafName,
                file.Path,
                isDirectory: false,
                depth: segments.Length - 1,
                statusBadge: file.StatusBadge,
                statusBrush: file.StatusBrush,
                insertionsText: file.InsertionsText,
                deletionsText: file.DeletionsText,
                findingCount: file.FindingCount,
                openThreadCount: file.OpenThreadCount)
            { IsSelected = string.Equals(file.Path, selectedPath, StringComparison.Ordinal), };
            items.Add(treeItem);
        }

        return items;
    }
}