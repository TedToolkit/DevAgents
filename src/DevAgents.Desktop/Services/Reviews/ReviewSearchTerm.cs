// -----------------------------------------------------------------------
// <copyright file="ReviewSearchTerm.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal sealed class ReviewSearchTerm : SearchTerm<ObservedReview>
{
    private readonly bool? _expectedDraft;

    private readonly int? _referenceNumber;

    public ReviewSearchTerm(QueryToken token)
        : base(token, ReviewQuery.Engine)
    {
        _expectedDraft = ParseExpectedDraft(Qualifier, Value);
        _referenceNumber = Qualifier.Length == 0
            && (Value.StartsWith('#', StringComparison.Ordinal) || Value.StartsWith('!', StringComparison.Ordinal))
            && int.TryParse(Value.AsSpan(1), CultureInfo.InvariantCulture, out var parsed)
            ? parsed : null;
    }

    protected override bool MatchesSpecific(ObservedReview row, string? reference, string? currentLogin)
    {
        var pullRequest = row.PullRequest;
        return Qualifier switch
        {
            "REVIEWER" => MatchesAnyAccount(pullRequest.Reviewers, currentLogin),
            "BASE" => Equal(pullRequest.TargetBranch, Value),
            "HEAD" => Equal(pullRequest.SourceBranch, Value),
            "IS" or "DRAFT" => _expectedDraft is { } expected && pullRequest.IsDraft == expected,
            _ => MatchesText(pullRequest, reference),
        };
    }

    private static bool? ParseExpectedDraft(string qualifier, string value)
    {
        if (qualifier == "IS")
        {
            return value.ToUpperInvariant() switch
            {
                "DRAFT" => true,
                "READY" => false,
                _ => null,
            };
        }

        return qualifier == "DRAFT" && bool.TryParse(value, out var expected) ? expected : null;
    }

    protected override bool HasSpecificValue(ObservedReview row, string qualifier)
    {
        return qualifier == "REVIEWER" && row.PullRequest.Reviewers.Count > 0;
    }

    private bool MatchesText(NativePullRequest pullRequest, string? reference)
    {
        if (_referenceNumber is { } refNumber)
        {
            return pullRequest.Number == refNumber || Equal(reference, Value);
        }

        if (Value.StartsWith('#', StringComparison.Ordinal) || Value.StartsWith('!', StringComparison.Ordinal))
        {
            return Equal(reference, Value);
        }

        var number = pullRequest.Number.ToString(CultureInfo.InvariantCulture);
        if (Contains(pullRequest.Title) || Contains(pullRequest.Body) || Contains(number) || Contains(reference)
            || Contains(pullRequest.SourceBranch) || Contains(pullRequest.TargetBranch)
            || Contains(pullRequest.Author?.Login))
        {
            return true;
        }

        foreach (var reviewer in pullRequest.Reviewers)
        {
            if (Contains(reviewer.Login))
            {
                return true;
            }
        }

        foreach (var assignee in pullRequest.Assignees)
        {
            if (Contains(assignee.Login))
            {
                return true;
            }
        }

        foreach (var label in pullRequest.Labels)
        {
            if (Contains(label.Name))
            {
                return true;
            }
        }

        return false;
    }
}