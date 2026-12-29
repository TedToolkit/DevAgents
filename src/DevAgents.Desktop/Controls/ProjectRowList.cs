// -----------------------------------------------------------------------
// <copyright file="ProjectRowList.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;

namespace DevAgents.Desktop.Controls;

/// <summary>Reuses styled rows while the virtualizing panel recycles their visual hosts.</summary>
internal sealed class ProjectRowList : ItemsControl
{
    private readonly HashSet<RowHost> _retired = [];

    private bool _releaseQueued;

    public ProjectRowList()
    {
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
    }

    protected override Type StyleKeyOverride
    {
        get
        {
            return typeof(ItemsControl);
        }
    }

    protected override Control CreateContainerForItemOverride(object? item, int index, object? recycleKey)
    {
        return new RowHost(ItemTemplate?.Build(item) ?? throw new InvalidOperationException("A project row template is required."));
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        var host = (RowHost)container;
        _retired.Remove(host);
        var row = host.Row;
        row.DataContext = item;
        if (row.Parent is not null)
        {
            return;
        }

        LogicalChildren.Add(row);
    }

    protected override void ClearContainerForItemOverride(Control container)
    {
        base.ClearContainerForItemOverride(container);
        _retired.Add((RowHost)container);
        if (_releaseQueued)
        {
            return;
        }

        _releaseQueued = true;
        Dispatcher.UIThread.Post(ReleaseUnusedRows, DispatcherPriority.Loaded);
    }

    private void ReleaseUnusedRows()
    {
        foreach (var host in _retired)
        {
            LogicalChildren.Remove(host.Row);
            host.Row.DataContext = null;
            host.DataContext = null;
        }

        _retired.Clear();
        _releaseQueued = false;
    }

    /// <summary>Only the visual host needs to detach when the panel reuses a row in the same layout pass.</summary>
    private sealed class RowHost : Control
    {
        public RowHost(Control row)
        {
            Row = row;
            VisualChildren.Add(row);
        }

        public Control Row { get; }
    }
}