// -----------------------------------------------------------------------
// <copyright file="StatusSummarySnapshot.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Models;

internal sealed record StatusSummarySnapshot<TChoice>(
    IReadOnlyList<TChoice> All,
    IReadOnlyList<TChoice> Active,
    IReadOnlyList<TChoice> Archived,
    IReadOnlyList<TChoice> Highlights,
    int ActiveTotal,
    int ArchivedTotal)
{
    public bool HasHighlights
    {
        get
        {
            return Highlights.Count > 0;
        }
    }

    public bool HasActive
    {
        get
        {
            return ActiveTotal > 0;
        }
    }

    public bool HasArchived
    {
        get
        {
            return ArchivedTotal > 0;
        }
    }
}