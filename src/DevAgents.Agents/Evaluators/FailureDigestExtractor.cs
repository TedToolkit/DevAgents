// -----------------------------------------------------------------------
// <copyright file="FailureDigestExtractor.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text;

namespace DevAgents.Agents.Evaluators;

public static class FailureDigestExtractor
{
    private static readonly string[] _highSignalTokens =
    [
        ": error ",
        "error CS",
        "error MSB",
        "error NU",
        "Failed!",
        "FAIL",
        "Exception:",
        "Assertion",
        "broken link",
        "frame violation",
        "secret",
        "unclosed",
        "not found",
    ];

    /// <summary>Deterministically extracts a compact, high-signal failure digest without invoking AI.</summary>
    /// <param name="stdout">Captured standard output.</param>
    /// <param name="stderr">Captured standard error.</param>
    /// <param name="maxLines">Maximum number of lines to keep.</param>
    /// <param name="maxChars">Maximum character budget.</param>
    /// <returns>Compact failure summary.</returns>
    public static string Extract(string? stdout, string? stderr, int maxLines = 40, int maxChars = 4000)
    {
        if (maxLines <= 0 || maxChars <= 0)
        {
            return "";
        }

        var combined = string.Join('\n', new[] { stderr, stdout, }.Where(text => !string.IsNullOrWhiteSpace(text)));
        if (string.IsNullOrWhiteSpace(combined))
        {
            return "";
        }

        var allLines = combined.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var selected = new List<string>(maxLines);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in allLines)
        {
            if (selected.Count >= maxLines)
            {
                break;
            }

            if ((line.StartsWith("error ", StringComparison.OrdinalIgnoreCase)
                || (selected.Count > 0 && line.Contains(".cs:line ", StringComparison.Ordinal))
                || _highSignalTokens.Any(token => line.Contains(token, StringComparison.OrdinalIgnoreCase)))
                && seen.Add(line))
            {
                selected.Add(line);
            }
        }

        if (selected.Count == 0)
        {
            foreach (var line in allLines.TakeLast(maxLines))
            {
                if (seen.Add(line))
                {
                    selected.Add(line);
                }
            }
        }

        var sb = new StringBuilder();
        foreach (var line in selected)
        {
            if (sb.Length + line.Length + 1 > maxChars)
            {
                break;
            }

            sb.AppendLine(line);
        }

        return sb.ToString().TrimEnd();
    }
}