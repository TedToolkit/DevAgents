// -----------------------------------------------------------------------
// <copyright file="IssueTargetBranch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.RegularExpressions;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Tasks;

internal static partial class IssueTargetBranch
{
    internal static (string Branch, string? Diagnostic) Resolve(NativeIssue issue, string defaultBranch)
    {
        var fields = (issue.Fields ?? []).Where(field => field.Name.Equals("Target branch", StringComparison.OrdinalIgnoreCase)
            || field.Name.Equals("目标分支", StringComparison.Ordinal)).Select(field => field.Value);
        var body = BodyTargets(issue.Body ?? "");
        var branches = fields.Concat(body).Select(Unwrap)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
        return branches.Length switch
        {
            0 => (defaultBranch, null),
            1 => (branches[0], null),
            _ => (defaultBranch, "The Issue declares conflicting target branches. Clarify its target before preparing Tasks."),
        };
    }

    private static IEnumerable<string> BodyTargets(string markdown)
    {
        var fenceCharacter = '\0';
        var fenceLength = 0;
        foreach (var rawLine in markdown.Split('\n'))
        {
            var line = rawLine.TrimStart();
            if (line.Length >= 3 && line[0] is '`' or '~' && line[0] == line[1] && line[1] == line[2])
            {
                var length = line.TakeWhile(character => character == line[0]).Count();
                if (fenceLength == 0)
                {
                    fenceCharacter = line[0];
                    fenceLength = length;
                }
                else if (line[0] == fenceCharacter && length >= fenceLength && string.IsNullOrWhiteSpace(line[length..]))
                {
                    fenceLength = 0;
                }

                continue;
            }

            if (fenceLength == 0 && TargetLinePattern().Match(rawLine) is { Success: true, } match)
            {
                yield return match.Groups[1].Value;
            }
        }
    }

    private static string Unwrap(string value)
    {
        var branch = value.Trim();
        foreach (var marker in new[] { "`", "**", "__", })
        {
            if (branch.Length > marker.Length * 2 && branch.StartsWith(marker, StringComparison.Ordinal)
                && branch.EndsWith(marker, StringComparison.Ordinal))
            {
                return branch[marker.Length..^marker.Length].Trim();
            }
        }

        return branch;
    }

    [GeneratedRegex(@"^[ \t]*(?:[-+*][ \t]+)?(?:\*\*|__)?(?:target[ \t]+branch|目标分支)(?:\*\*|__)?[ \t]*[:：](?:\*\*|__)?[ \t]*([^\r\n]+)\r?$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TargetLinePattern();
}