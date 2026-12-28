// -----------------------------------------------------------------------
// <copyright file="ProjectRows.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Services;

internal static class ProjectRows
{
    internal static (Uri Url, long NativeId) IssueIdentity(ObservedIssue issue)
    {
        return (issue.Issue.Url, issue.Issue.Id);
    }

    internal static (Uri Url, long NativeId) ReviewIdentity(ObservedReview review)
    {
        return (review.PullRequest.Url, review.PullRequest.Id);
    }

    internal static IReadOnlyList<T> Retain<T, TKey>(IReadOnlyList<T>? previous, IReadOnlyList<T> current,
        Func<T, TKey> key, Func<T, T, bool> equivalent)
        where T : class
        where TKey : notnull
    {
        if (previous is not { Count: > 0, } || current.Count == 0)
        {
            return current;
        }

        var existing = new Dictionary<TKey, T>(previous.Count);
        foreach (var item in previous)
        {
            existing[key(item)] = item;
        }

        var result = new T[current.Count];
        var allUnchanged = previous.Count == current.Count;
        var comparer = EqualityComparer<T>.Default;
        for (var i = 0; i < current.Count; i++)
        {
            var item = current[i];
            if (existing.TryGetValue(key(item), out var old)
                && (ReferenceEquals(old, item) || comparer.Equals(old, item) || equivalent(old, item)))
            {
                result[i] = old;
                if (allUnchanged && !ReferenceEquals(old, previous[i]))
                {
                    allUnchanged = false;
                }
            }
            else
            {
                result[i] = item;
                allUnchanged = false;
            }
        }

        return allUnchanged ? previous : result;
    }

    internal static bool Same<T>(IReadOnlyList<T> previous, IReadOnlyList<T> current, Func<T, T, bool> equivalent)
    {
        if (previous.Count != current.Count)
        {
            return false;
        }

        for (var i = 0; i < previous.Count; i++)
        {
            if (!equivalent(previous[i], current[i]))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool SameReview(ManagedReview left, ManagedReview right)
    {
        return left.Id == right.Id
            && left.NativeId == right.NativeId
            && left.NativeNumber == right.NativeNumber
            && left.NativeUrl == right.NativeUrl
            && left.CandidateRevisions.SequenceEqual(right.CandidateRevisions, StringComparer.Ordinal);
    }
}