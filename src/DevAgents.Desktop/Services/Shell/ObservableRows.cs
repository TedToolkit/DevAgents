// -----------------------------------------------------------------------
// <copyright file="ObservableRows.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Collections;

namespace DevAgents.Desktop.Services;

internal static class ObservableRows
{
    internal static bool Reconcile<T, TKey>(
        AvaloniaList<T> rows,
        IReadOnlyList<T> items,
        Func<T, TKey> keySelector,
        Func<T, T, bool> isUnchanged)
        where TKey : notnull
    {
        if (items.Count == 0)
        {
            if (rows.Count == 0)
            {
                return false;
            }

            rows.Clear();
            return true;
        }

        // Appending a message or refreshing an existing row should not rebuild the identity index.
        var shared = Math.Min(rows.Count, items.Count);
        var common = 0;
        while (common < shared && EqualityComparer<TKey>.Default.Equals(keySelector(rows[common]), keySelector(items[common])))
        {
            common++;
        }

        if (common == shared)
        {
            var updated = rows.Count != items.Count;
            for (var i = 0; i < shared; i++)
            {
                if (isUnchanged(rows[i], items[i]))
                {
                    continue;
                }

                rows[i] = items[i];
                updated = true;
            }

            if (rows.Count < items.Count)
            {
                rows.AddRange(items.Skip(shared));
            }
            else if (rows.Count > items.Count)
            {
                rows.RemoveRange(shared, rows.Count - shared);
            }

            return updated;
        }

        var wanted = items.Select(keySelector).ToHashSet();
        var changed = false;
        var removedCount = 0;
        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(keySelector(rows[index])))
            {
                removedCount++;
            }
        }

        if (removedCount > rows.Count / 2)
        {
            rows.Clear();
            rows.AddRange(items);
            return true;
        }

        for (var index = rows.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(keySelector(rows[index])))
            {
                rows.RemoveAt(index);
                changed = true;
            }
        }

        var indexByIdentity = new Dictionary<TKey, int>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            indexByIdentity[keySelector(rows[i])] = i;
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (index >= rows.Count)
            {
                rows.AddRange(items.Skip(index));
                return true;
            }

            var item = items[index];
            var targetId = keySelector(item);
            if (!EqualityComparer<TKey>.Default.Equals(keySelector(rows[index]), targetId))
            {
                if (indexByIdentity.TryGetValue(targetId, out var existingIndex) && existingIndex > index)
                {
                    rows.Move(existingIndex, index);
                    for (var k = index; k <= existingIndex; k++)
                    {
                        indexByIdentity[keySelector(rows[k])] = k;
                    }
                }
                else
                {
                    rows.Insert(index, item);
                    for (var k = index; k < rows.Count; k++)
                    {
                        indexByIdentity[keySelector(rows[k])] = k;
                    }
                }

                changed = true;
            }

            if (isUnchanged(rows[index], item))
            {
                continue;
            }

            rows[index] = item;
            changed = true;
        }

        // A repeated key may have matched more old rows than the new snapshot contains.
        if (rows.Count > items.Count)
        {
            rows.RemoveRange(items.Count, rows.Count - items.Count);
            return true;
        }

        return changed;
    }
}