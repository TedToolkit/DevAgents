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

        // Stable refreshes need neither a key index nor a copy of the previous snapshot.
        Dictionary<TKey, T>? existing = null;
        var result = previous.Count == current.Count ? null : new T[current.Count];
        for (var i = 0; i < current.Count; i++)
        {
            var item = current[i];
            var id = key(item);
            T? old;
            if (existing is null && i < previous.Count && EqualityComparer<TKey>.Default.Equals(id, key(previous[i])))
            {
                old = previous[i];
            }
            else
            {
                existing ??= Index(previous, key);
                existing.TryGetValue(id, out old);
            }

            if (old is not null && (ReferenceEquals(old, item) || EqualityComparer<T>.Default.Equals(old, item) || equivalent(old, item)))
            {
                item = old;
            }

            if (result is null && ReferenceEquals(item, previous[i]))
            {
                continue;
            }

            result ??= previous.ToArray();
            result[i] = item;
        }

        return result ?? previous;
    }

    private static Dictionary<TKey, T> Index<T, TKey>(IReadOnlyList<T> rows, Func<T, TKey> key)
        where TKey : notnull
    {
        var index = new Dictionary<TKey, T>(rows.Count);
        foreach (var row in rows)
        {
            index[key(row)] = row;
        }

        return index;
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