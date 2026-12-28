// -----------------------------------------------------------------------
// <copyright file="IssueRelationshipRow.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed record IssueRelationshipRow(string Direction, MaterialIconKind Icon, NativeIssueLink Link, bool SameRepository)
{
    public string Reference
    {
        get
        {
            var repository = SameRepository ? "" : Link.Repository;
            return $"{repository}#{Link.Number.ToString(CultureInfo.InvariantCulture)}";
        }
    }

    public bool IsOpen
    {
        get
        {
            return Link.State == "open";
        }
    }

    public string State
    {
        get
        {
            return IsOpen ? Localization.Issues.StateOpen : Localization.Issues.StateClosed;
        }
    }

    internal static IReadOnlyList<IssueRelationshipRow> Create(NativeIssue? issue)
    {
        if (issue?.Relationships is not { } relationships)
        {
            return [];
        }

        var repository = new Uri(issue.Url, ".");
        var rows = new List<IssueRelationshipRow>();
        if (relationships.Parent is { } parent)
        {
            Add(Localization.Issues.ParentIssue, MaterialIconKind.ArrowUp, [parent,]);
        }

        Add(Localization.Issues.SubIssues, MaterialIconKind.SourceBranch, relationships.SubIssues);
        Add(Localization.Issues.BlockedBy, MaterialIconKind.Cancel, relationships.BlockedBy);
        Add(Localization.Issues.Blocking, MaterialIconKind.ArrowRightBold, relationships.Blocking);
        return rows;

        void Add(string direction, MaterialIconKind icon, IReadOnlyList<NativeIssueLink> links)
        {
            for (var index = 0; index < links.Count; index++)
            {
                var link = links[index];
                var sameRepository = repository.Equals(new Uri(link.Url, "."));
                rows.Add(new(index == 0 ? direction : "", icon, link, sameRepository));
            }
        }
    }
}