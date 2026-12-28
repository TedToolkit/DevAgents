// -----------------------------------------------------------------------
// <copyright file="NativeIssueRelationships.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

public sealed record NativeIssueRelationships(NativeIssueLink? Parent, IReadOnlyList<NativeIssueLink> SubIssues,
    IReadOnlyList<NativeIssueLink> BlockedBy, IReadOnlyList<NativeIssueLink> Blocking, bool IsComplete)
{
    public bool Matches(NativeIssueRelationships? other)
    {
        return other is not null && Parent == other.Parent && IsComplete == other.IsComplete
            && SubIssues.SequenceEqual(other.SubIssues) && BlockedBy.SequenceEqual(other.BlockedBy)
            && Blocking.SequenceEqual(other.Blocking);
    }
}