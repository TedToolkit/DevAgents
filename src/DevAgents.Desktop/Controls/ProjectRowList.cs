// -----------------------------------------------------------------------
// <copyright file="ProjectRowList.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Threading;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Reuses styled rows while the virtualizing panel recycles their visual hosts.</summary>
[SuppressMessage("Design", "CA1001", Justification = "Avalonia controls release scroll work at the next input turn or on visual detach.")]
internal sealed class ProjectRowList : ItemsControl
{
    private readonly HashSet<RowHost> _retired = [];

    private readonly List<RowHost> _reserved = [];

    private readonly Queue<RowHost> _prepared = [];

    private ScrollViewer? _scroll;

    private UiWorkScope? _layoutWork;

    private bool _releaseQueued;

    private bool _firstLayout = true;

    public ProjectRowList()
    {
        ItemsPanel = new FuncTemplate<Panel?>(static () => new VirtualizingStackPanel());
    }

    /// <summary>Reuses visuals on flat lists. Hierarchical Issue rows use their own pinned header layout.</summary>
    public static ITemplate<Panel?> RecyclingPanel { get; } = new FuncTemplate<Panel?>(static () => new ProjectRowPanel());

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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ItemsSourceProperty && (change.Property != ItemCountProperty || ItemCount != 0))
        {
            return;
        }

        _firstLayout = true;
    }

    protected override bool NeedsContainerOverride(object? item, int index, out object? recycleKey)
    {
        // A completed query can deliver the entire first viewport without an
        // offset change. Cover template creation as well as later recycling.
        if (_firstLayout && _scroll is not null && IsEffectivelyVisible)
        {
            _firstLayout = false;
            BeginLayoutWork();
        }

        return base.NeedsContainerOverride(item, index, out recycleKey);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!OperatingSystem.IsWindows() || Parent is not ScrollViewer scroll)
        {
            return;
        }

        _scroll = scroll;
        scroll.PropertyChanged += OnScrollPropertyChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroll is not null)
        {
            _scroll.PropertyChanged -= OnScrollPropertyChanged;
            _scroll = null;
        }

        EndLayoutWork();
        ReleaseReservedRows();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScrollPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property != ScrollViewer.OffsetProperty || !IsEffectivelyVisible)
        {
            return;
        }

        BeginLayoutWork();
    }

    private void BeginLayoutWork()
    {
        if (_layoutWork is not null)
        {
            return;
        }

        // Row recycling runs at render priority, ahead of input. Give it one scheduling
        // step only until the dispatcher reaches this position in the input queue.
        _layoutWork = new();
        var work = _layoutWork;
        Dispatcher.UIThread.Post(() =>
        {
            if (_layoutWork != work)
            {
                return;
            }

            EndLayoutWork();
        }, DispatcherPriority.Input);
    }

    private void EndLayoutWork()
    {
        _layoutWork?.Dispose();
        _layoutWork = null;
    }

    private void ReleaseReservedRows()
    {
        foreach (var host in _reserved)
        {
            LogicalChildren.Remove(host.Row);
        }

        _prepared.Clear();
        _reserved.Clear();
        (ItemsPanelRoot as ProjectRowPanel)?.ReleaseUnusedVisuals(_reserved);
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

        (ItemsPanelRoot as ProjectRowPanel)?.ReleaseUnusedVisuals(_reserved);
        _retired.Clear();
        _releaseQueued = false;
    }
}