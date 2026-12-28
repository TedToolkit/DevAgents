// -----------------------------------------------------------------------
// <copyright file="StatusSummaryBuilder.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class StatusSummaryBuilder
{
    public static StatusSummarySnapshot<TChoice> Build<TStatus, TChoice>(
        IEnumerable<TStatus> statuses,
        IReadOnlyList<TStatus> displayOrder,
        Func<TStatus, bool> isArchived,
        Func<TStatus, bool> isHighlight,
        Func<TStatus, int, TChoice> createChoice)
        where TStatus : notnull
    {
        var counts = new Dictionary<TStatus, int>();
        var activeTotal = 0;
        var archivedTotal = 0;

        foreach (var status in statuses)
        {
            counts[status] = counts.GetValueOrDefault(status) + 1;
            if (isArchived(status))
            {
                archivedTotal++;
            }
            else
            {
                activeTotal++;
            }
        }

        var all = new TChoice[displayOrder.Count];
        var active = new List<TChoice>(displayOrder.Count);
        var archived = new List<TChoice>(4);
        var highlights = new List<TChoice>(4);

        for (var i = 0; i < displayOrder.Count; i++)
        {
            var status = displayOrder[i];
            var count = counts.GetValueOrDefault(status);
            var choice = createChoice(status, count);
            all[i] = choice;

            if (isArchived(status))
            {
                archived.Add(choice);
            }
            else
            {
                active.Add(choice);
            }

            if (count > 0 && isHighlight(status))
            {
                highlights.Add(choice);
            }
        }

        return new(all, active.ToArray(), archived.ToArray(), highlights.ToArray(), activeTotal, archivedTotal);
    }
}