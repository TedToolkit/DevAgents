// -----------------------------------------------------------------------
// <copyright file="StructuredSearch.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

internal sealed class StructuredSearch<TRow, TManaged>(
    StructuredQueryEngine engine,
    Func<QueryToken, SearchTerm<TRow>> createTerm,
    Func<TRow, SearchFields> metadata,
    Func<TManaged, (Uri Url, long Id, string Reference)> identify)
{
    public IReadOnlyList<TRow> Apply(IReadOnlyList<TRow> observed, IReadOnlyList<TManaged> managed,
        string query, string? currentLogin, Func<TRow, string?>? projectPath = null, Func<TRow, string?>? projectLogin = null)
    {
        int Number(TRow row)
        {
            return metadata(row).Number;
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return observed.OrderByDescending(Number).ToArray();
        }

        var terms = new List<SearchTerm<TRow>>();
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sort = SortOrder.Unspecified;
        var needsReference = false;
        foreach (var token in StructuredQueryEngine.Tokenize(query))
        {
            var qualifier = token.Qualifier;
            var value = token.Value;
            if (engine.IsObsoleteQualifier(qualifier)
                || (engine.IsQualifier(qualifier) && value.Length == 0)
                || (StructuredQueryEngine.IsTimeQualifier(qualifier) && !QueryDateFilter.TryParse(value, out _)))
            {
                continue;
            }

            if (qualifier.Equals("sort", StringComparison.OrdinalIgnoreCase) && TryReadSort(value, out var order))
            {
                sort = order;
                continue;
            }

            if (qualifier.Equals("project", StringComparison.OrdinalIgnoreCase))
            {
                projects.Add(value);
                continue;
            }

            var term = createTerm(token);
            needsReference |= term.NeedsReference;
            terms.Add(term);
        }

        Dictionary<(Uri Url, long Id), string>? references = null;
        if (needsReference && managed.Count > 0)
        {
            references = new(managed.Count);
            foreach (var item in managed)
            {
                var (url, id, reference) = identify(item);
                references.TryAdd((url, id), reference);
            }
        }

        bool Matches(TRow row)
        {
            var login = projectLogin is null ? currentLogin : projectLogin(row);
            var path = projectPath?.Invoke(row);
            if (projects.Count > 0 && (path is null || !projects.Contains(path)))
            {
                return false;
            }

            var fields = metadata(row);
            string? reference = null;
            references?.TryGetValue((fields.Url, fields.Id), out reference);
            foreach (var term in terms)
            {
                if (!term.Matches(row, fields, reference, login, path))
                {
                    return false;
                }
            }

            return true;
        }

        var matches = observed.Where(Matches);
        return sort switch
        {
            SortOrder.Oldest => matches.OrderBy(row => metadata(row).Created ?? DateTimeOffset.MinValue).ThenBy(Number).ToArray(),
            SortOrder.RecentlyUpdated => matches.OrderByDescending(row => metadata(row).Updated).ThenByDescending(Number).ToArray(),
            SortOrder.LeastRecentlyUpdated => matches.OrderBy(row => metadata(row).Updated).ThenBy(Number).ToArray(),
            SortOrder.Newest => matches.OrderByDescending(row => metadata(row).Created ?? DateTimeOffset.MinValue)
                .ThenByDescending(Number).ToArray(),
            _ => matches.OrderByDescending(Number).ToArray(),
        };
    }

    private static bool TryReadSort(string value, out SortOrder sort)
    {
        sort = value.ToUpperInvariant() switch
        {
            "CREATED-ASC" => SortOrder.Oldest,
            "CREATED-DESC" => SortOrder.Newest,
            "UPDATED-ASC" => SortOrder.LeastRecentlyUpdated,
            "UPDATED-DESC" => SortOrder.RecentlyUpdated,
            _ => SortOrder.Unspecified,
        };
        return sort != SortOrder.Unspecified;
    }

    private enum SortOrder
    {
        Unspecified = 0,

        Newest = 1,

        Oldest = 2,

        RecentlyUpdated = 3,

        LeastRecentlyUpdated = 4,
    }
}