// -----------------------------------------------------------------------
// <copyright file="StatusFilter.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

internal sealed class StatusFilter<T>(IReadOnlyList<T> order, Func<T, bool> archived, bool? initial = false)
    where T : struct, Enum
{
    private readonly Dictionary<T, int> _counts = [];

    public IReadOnlyList<T> Order { get; } = order;

    public int Active { get; private set; }

    public int Archived { get; private set; }

    public T? Status { get; private set; }

    public bool? Archive { get; private set; } = initial;

    public int Count(T status)
    {
        return _counts.GetValueOrDefault(status);
    }

    public bool IsArchived(T status)
    {
        return archived(status);
    }

    public bool Matches(T status)
    {
        return Status is { } selected ? selected.Equals(status) : Archive is null || Archive == archived(status);
    }

    public void Select(bool? archive, T? status = null)
    {
        Status = status;
        Archive = archive;
    }

    public void ResetCounts()
    {
        _counts.Clear();
        Active = 0;
        Archived = 0;
    }

    public void CountItem(T status)
    {
        _counts[status] = Count(status) + 1;
        if (archived(status))
        {
            Archived++;
        }
        else
        {
            Active++;
        }
    }
}