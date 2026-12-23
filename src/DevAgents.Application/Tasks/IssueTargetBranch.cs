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
        var body = TargetLinePattern().Matches(issue.Body ?? "").Select(match => match.Groups[1].Value);
        var branches = fields.Concat(body).Select(Unwrap)
            .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.Ordinal).ToArray();
        return branches.Length switch
        {
            0 => (defaultBranch, null),
            1 => (branches[0], null),
            _ => (defaultBranch, "The Issue declares conflicting target branches. Clarify its target before preparing Tasks."),
        };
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