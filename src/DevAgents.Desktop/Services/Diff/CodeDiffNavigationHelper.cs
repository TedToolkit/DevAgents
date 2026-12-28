// -----------------------------------------------------------------------
// <copyright file="CodeDiffNavigationHelper.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Services;

internal static class CodeDiffNavigationHelper
{
    public static string FormatViewedProgress(IReadOnlyList<CodeDiffFileItem> files)
    {
        if (files.Count == 0)
        {
            return "";
        }

        var viewed = files.Count(static file => file.IsViewed);
        return string.Create(CultureInfo.InvariantCulture, $"{viewed} / {files.Count} {Localization.Tasks.DeliveryViewed}");
    }

    public static string FormatSummaryFiles(int count)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{count} {Localization.Tasks.DeliveryFilesChanged}");
    }

    public static string FormatSignedCount(char sign, int count)
    {
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{count}");
    }

    public static IReadOnlyList<CodeDiffFileItem> FilterFiles(
        IReadOnlyList<CodeDiffFileItem> files,
        string? filterText,
        bool matchDisplayPath)
    {
        if (string.IsNullOrWhiteSpace(filterText))
        {
            return files;
        }

        var query = filterText.Trim();
        return files
            .Where(file => (matchDisplayPath ? file.DisplayPath : file.Path)
                .Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    public static CodeDiffFileItem? ResolveSelection(
        IReadOnlyList<CodeDiffFileItem> matching,
        CodeDiffFileItem? current)
    {
        if (matching.Count == 0)
        {
            return null;
        }

        if (current is not null && matching.Contains(current))
        {
            return current;
        }

        return matching[0];
    }

    public static CodeDiffFileItem? StepSelection(
        IReadOnlyList<CodeDiffFileItem> filtered,
        CodeDiffFileItem? current,
        int delta)
    {
        if (filtered.Count == 0)
        {
            return null;
        }

        var index = -1;
        if (current is not null)
        {
            for (var i = 0; i < filtered.Count; i++)
            {
                if (ReferenceEquals(filtered[i], current) || Equals(filtered[i], current))
                {
                    index = i;
                    break;
                }
            }
        }

        var nextIndex = index < 0
            ? 0
            : Math.Clamp(index + delta, 0, filtered.Count - 1);
        return filtered[nextIndex];
    }

    public static CodeDiffFileItem? FindFileByPath(
        IReadOnlyList<CodeDiffFileItem> files,
        string fullPath)
    {
        return files.FirstOrDefault(file => string.Equals(file.Path, fullPath, StringComparison.Ordinal))
            ?? files.FirstOrDefault(file => string.Equals(file.Path, fullPath, StringComparison.OrdinalIgnoreCase));
    }

    public static string? LocalPath(string? checkoutRoot, string path)
    {
        return !string.IsNullOrWhiteSpace(checkoutRoot)
            ? Path.Combine(checkoutRoot, path.Replace('/', Path.DirectorySeparatorChar))
            : null;
    }

    public static void OpenLocalFile(CodeDiffFileItem? item)
    {
        if (item?.CanOpenLocalFile != true || string.IsNullOrWhiteSpace(item.LocalFilePath))
        {
            return;
        }

        using var process = Process.Start(new ProcessStartInfo(item.LocalFilePath) { UseShellExecute = true, });
    }

    public static void RebuildTree(
        ObservableCollection<CodeDiffFileTreeItem> treeItems,
        IReadOnlyList<CodeDiffFileItem> files)
    {
        var tree = CodeDiffFileTreeBuilder.Build(files);
        WorkspaceNavigationBuilder.Reconcile(treeItems, tree);
    }
}