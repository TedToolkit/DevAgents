// -----------------------------------------------------------------------
// <copyright file="ProjectRowPanel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Collections.Specialized;

using Avalonia.Controls;

namespace DevAgents.Desktop.Controls;

/// <summary>Keeps recycled row visuals attached until the panel finishes reusing containers.</summary>
internal sealed class ProjectRowPanel : VirtualizingStackPanel
{
    protected override void ChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // The virtualizer hides a recycled host, removes it, then adds it back for
        // a different item. Keep these invisible visuals after the active children.
        // Forward moves through Panel so child indexes and layout still update.
        if (e.Action == NotifyCollectionChangedAction.Remove && e.OldItems is [RowHost { IsVisible: false, } retired])
        {
            e = new(NotifyCollectionChangedAction.Move, retired, VisualChildren.Count - 1, e.OldStartingIndex);
        }
        else if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is [RowHost reused])
        {
            var index = VisualChildren.IndexOf(reused);
            if (index >= 0)
            {
                e = new(NotifyCollectionChangedAction.Move, reused, e.NewStartingIndex, index);
            }
        }

        base.ChildrenChanged(sender, e);
    }

    internal void ReleaseUnusedVisuals(List<RowHost> reserved)
    {
        // A host may be reused one layout pass later. Only retain the cleared
        // template already reserved by the list, never the whole recycle pool.
        for (var i = VisualChildren.Count - 1; i >= Children.Count; i--)
        {
            if (VisualChildren[i] is not RowHost host || !reserved.Contains(host))
            {
                VisualChildren.RemoveAt(i);
            }
        }
    }
}