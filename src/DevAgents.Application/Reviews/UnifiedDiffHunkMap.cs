// -----------------------------------------------------------------------
// <copyright file="UnifiedDiffHunkMap.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Reviews;

public sealed partial class UnifiedDiffHunkMap
{
    private readonly Dictionary<string, (HashSet<int> RightLines, HashSet<int> LeftLines)> _files = new(StringComparer.Ordinal);

    private UnifiedDiffHunkMap()
    {
    }

    public static UnifiedDiffHunkMap Parse(IEnumerable<ReviewDiffFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var map = new UnifiedDiffHunkMap();
        foreach (var file in files)
        {
            if (file.IsBinary || string.IsNullOrWhiteSpace(file.UnifiedDiff))
            {
                continue;
            }

            var (rightLines, leftLines) = ParsePatchLines(file.UnifiedDiff);
            map._files[file.Path] = (rightLines, leftLines);
            if (!string.IsNullOrWhiteSpace(file.PreviousPath))
            {
                map._files.TryAdd(file.PreviousPath, (rightLines, leftLines));
            }
        }

        return map;
    }

    public bool ContainsLine(string filePath, ReviewDiffSide side, int line)
    {
        if (string.IsNullOrWhiteSpace(filePath) || line <= 0 || side == ReviewDiffSide.General)
        {
            return false;
        }

        if (!_files.TryGetValue(filePath, out var entry))
        {
            return false;
        }

        return side == ReviewDiffSide.Left
            ? entry.LeftLines.Contains(line)
            : entry.RightLines.Contains(line);
    }

    public bool TryResolveAnchor(
        ReviewDiffFile? file,
        ReviewDiffSide side,
        int? startLine,
        int? endLine,
        out int resolvedLine,
        out int? resolvedStartLine)
    {
        resolvedLine = 0;
        resolvedStartLine = null;
        if (file?.IsBinary != false
            || file.IsTruncated
            || string.IsNullOrWhiteSpace(file.UnifiedDiff)
            || side == ReviewDiffSide.General)
        {
            return false;
        }

        var targetLine = endLine ?? startLine;
        if (targetLine is not { } line || line <= 0)
        {
            return false;
        }

        if (!ContainsLine(file.Path, side, line))
        {
            return false;
        }

        if (startLine is { } start && start > 0 && start < line && ContainsLine(file.Path, side, start))
        {
            resolvedStartLine = start;
        }

        resolvedLine = line;
        return true;
    }

    private static (HashSet<int> RightLines, HashSet<int> LeftLines) ParsePatchLines(string patch)
    {
        var rightLines = new HashSet<int>();
        var leftLines = new HashSet<int>();
        var oldLine = 0;
        var newLine = 0;
        var inHunk = false;

        foreach (var rawLine in patch.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine.StartsWith("@@", StringComparison.Ordinal))
            {
                var match = HunkHeaderRegex().Match(rawLine);
                if (match.Success)
                {
                    oldLine = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    newLine = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                    inHunk = true;
                }

                continue;
            }

            if (!inHunk)
            {
                continue;
            }

            if (rawLine.StartsWith('+', StringComparison.Ordinal))
            {
                if (newLine > 0)
                {
                    rightLines.Add(newLine++);
                }
            }
            else if (rawLine.StartsWith('-', StringComparison.Ordinal))
            {
                if (oldLine > 0)
                {
                    leftLines.Add(oldLine++);
                }
            }
            else if (!rawLine.StartsWith('\\', StringComparison.Ordinal))
            {
                if (oldLine > 0)
                {
                    leftLines.Add(oldLine++);
                }

                if (newLine > 0)
                {
                    rightLines.Add(newLine++);
                }
            }
        }

        return (rightLines, leftLines);
    }

    [GeneratedRegex(@"@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeaderRegex();
}