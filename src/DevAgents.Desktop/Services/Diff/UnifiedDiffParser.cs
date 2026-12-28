// -----------------------------------------------------------------------
// <copyright file="UnifiedDiffParser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Text.RegularExpressions;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static partial class UnifiedDiffParser
{
    public static List<TaskDeliveryDiffLineItem> Parse(string unifiedDiff)
    {
        if (string.IsNullOrEmpty(unifiedDiff))
        {
            return [];
        }

        var lines = unifiedDiff.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var items = new List<TaskDeliveryDiffLineItem>(lines.Length);
        var oldLine = 0;
        var newLine = 0;

        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal)
                || line.StartsWith("index ", StringComparison.Ordinal)
                || line.StartsWith("new file mode ", StringComparison.Ordinal)
                || line.StartsWith("deleted file mode ", StringComparison.Ordinal)
                || line.StartsWith("similarity index ", StringComparison.Ordinal)
                || line.StartsWith("rename from ", StringComparison.Ordinal)
                || line.StartsWith("rename to ", StringComparison.Ordinal)
                || line.StartsWith("--- ", StringComparison.Ordinal)
                || line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                continue;
            }

            if (line.StartsWith("@@", StringComparison.Ordinal))
            {
                var match = HunkHeaderRegex().Match(line);
                if (match.Success)
                {
                    oldLine = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    newLine = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                }

                items.Add(new(TaskDeliveryDiffLineKind.HunkHeader, "...", "...", "", line));
                continue;
            }

            if (line.StartsWith('+', StringComparison.Ordinal))
            {
                var currentNew = newLine > 0 ? newLine++ : (int?)null;
                var num = currentNew?.ToString(CultureInfo.InvariantCulture) ?? "";
                var code = line.Length > 1 ? line[1..] : "";
                items.Add(new(TaskDeliveryDiffLineKind.Added, "", num, "+", code, NewLineNumber: currentNew));
                continue;
            }

            if (line.StartsWith('-', StringComparison.Ordinal))
            {
                var currentOld = oldLine > 0 ? oldLine++ : (int?)null;
                var num = currentOld?.ToString(CultureInfo.InvariantCulture) ?? "";
                var code = line.Length > 1 ? line[1..] : "";
                items.Add(new(TaskDeliveryDiffLineKind.Removed, num, "", "-", code, OldLineNumber: currentOld));
                continue;
            }

            if (line.StartsWith("\\ No newline at end of file", StringComparison.Ordinal))
            {
                items.Add(new(TaskDeliveryDiffLineKind.HunkHeader, "", "", "\\", line));
                continue;
            }

            var ctxOld = oldLine > 0 ? oldLine++ : (int?)null;
            var ctxNew = newLine > 0 ? newLine++ : (int?)null;
            var oldCtx = ctxOld?.ToString(CultureInfo.InvariantCulture) ?? "";
            var newCtx = ctxNew?.ToString(CultureInfo.InvariantCulture) ?? "";
            var ctxCode = line.Length > 1 && line[0] == ' ' ? line[1..] : line;
            items.Add(new(TaskDeliveryDiffLineKind.Context, oldCtx, newCtx, " ", ctxCode, ctxOld, ctxNew));
        }

        return items;
    }

    [GeneratedRegex(@"@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeaderRegex();
}