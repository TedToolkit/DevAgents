// -----------------------------------------------------------------------
// <copyright file="IssueHierarchy.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed record IssueHierarchy(IReadOnlyList<ObservedIssue> Rows, IReadOnlyDictionary<Uri, IssueBranch> Branches)
{
    /// <summary>Group the filtered results using URLs to disambiguate equal numbers across repositories.</summary>
    internal static IssueHierarchy Create(IReadOnlyList<ObservedIssue> issues)
    {
        var branches = new Dictionary<Uri, IssueBranch>();
        if (!issues.Any(issue => issue.Issue.Relationships?.Parent is not null))
        {
            return new(issues, branches);
        }

        var visible = issues.Select(item => item.Issue.Url).ToHashSet();
        var children = issues.Where(item => item.Issue.Relationships?.Parent is not null)
            .ToLookup(item => item.Issue.Relationships!.Parent!.Url);
        var rows = new List<ObservedIssue>(issues.Count);
        var visited = new HashSet<ObservedIssue>(ReferenceEqualityComparer.Instance);
        foreach (var issue in issues)
        {
            if (issue.Issue.Relationships?.Parent is not { } parent || !visible.Contains(parent.Url))
            {
                Append(issue, null);
            }
        }

        // A stale cycle must neither hide results nor recurse forever.
        foreach (var issue in issues)
        {
            Append(issue, null);
        }

        return new(rows, branches);

        void Append(ObservedIssue item, IssueBranch? parent)
        {
            if (!visited.Add(item))
            {
                return;
            }

            var branch = new IssueBranch(item, parent, rows.Count);
            rows.Add(item);
            branches[item.Issue.Url] = branch;
            if (parent is not null)
            {
                parent.HasChildren = true;
            }

            foreach (var child in children[item.Issue.Url])
            {
                Append(child, branch);
            }
        }
    }
}