// -----------------------------------------------------------------------
// <copyright file="ProjectRowList.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;

namespace DevAgents.Desktop.Controls;

/// <summary>Reuses styled rows while the virtualizing panel recycles their visual hosts.</summary>
internal sealed class ProjectRowList : ItemsControl
{
    private readonly HashSet<RowHost> _retired = [];

    private readonly List<RowHost> _reserved = [];

    private readonly Queue<RowHost> _prepared = [];

    private bool _releaseQueued;

    public ProjectRowList()
    {
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
    }

    internal int ReserveLimit { get; set; }

    internal int ReservedCount
    {
        get
        {
            return _reserved.Count;
        }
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
        if (_prepared.TryDequeue(out var prepared))
        {
            return prepared;
        }

        return BuildHost(item);
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        var host = (RowHost)container;
        _retired.Remove(host);
        _reserved.Remove(host);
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
        Dispatcher.UIThread.Post(ReleaseUnusedRows, DispatcherPriority.Background);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ReleaseReservedRows();
        base.OnDetachedFromVisualTree(e);
    }

    private void ReleaseReservedRows()
    {
        foreach (var host in _reserved)
        {
            LogicalChildren.Remove(host.Row);
        }

        _prepared.Clear();
        _reserved.Clear();
    }

    internal bool TryReserveRow(object item, double width)
    {
        if (VisualRoot is null || ItemTemplate is null || _reserved.Count >= ReserveLimit)
        {
            return false;
        }

        // Measure the first snapshot so its badges can also reuse their templates.
        var host = BuildHost(item);
        host.Row.DataContext = item;
        LogicalChildren.Add(host.Row);
        host.Row.Measure(new Size(width, double.PositiveInfinity));
        host.Row.DataContext = null;
        _reserved.Add(host);
        _prepared.Enqueue(host);
        return true;
    }

    private RowHost BuildHost(object? item)
    {
        return new(ItemTemplate?.Build(item) ?? throw new InvalidOperationException("A project row template is required."));
    }

    private void ReleaseUnusedRows()
    {
        // A row can leave the viewport one layout pass before its host is
        // reused. Keep one empty template styled, without prebuilding a row.
        // The pinned overlay has its own explicit budget even while empty.
        var limit = ItemCount == 0 ? ReserveLimit : Math.Max(1, ReserveLimit);
        if (limit == 0)
        {
            ReleaseReservedRows();
        }

        foreach (var host in _retired)
        {
            if (_reserved.Count < limit && VisualRoot is not null)
            {
                _reserved.Add(host);
            }
            else
            {
                LogicalChildren.Remove(host.Row);
            }

            host.Row.DataContext = null;
            host.DataContext = null;
        }

        _retired.Clear();
        _releaseQueued = false;
    }
}