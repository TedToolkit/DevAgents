// -----------------------------------------------------------------------
// <copyright file="TaskStatusDiagramEdges.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Renders state-transition edges for the Task status flow diagram.</summary>
internal sealed class TaskStatusDiagramEdges : Control
{
    internal const double NODE_WIDTH = 118;

    internal const double NODE_HEIGHT = 44;

    public static readonly StyledProperty<TaskDisplayStatus?> HighlightedStatusProperty =
        AvaloniaProperty.Register<TaskStatusDiagramEdges, TaskDisplayStatus?>(nameof(HighlightedStatus));

    private static readonly Dictionary<TaskDisplayStatus, Point> _positions = new()
    {
        [TaskDisplayStatus.Backlog] = new(8, 10),
        [TaskDisplayStatus.Paused] = new(8, 102),
        [TaskDisplayStatus.NeedsConfirmation] = new(8, 194),
        [TaskDisplayStatus.Queued] = new(166, 10),
        [TaskDisplayStatus.Blocked] = new(166, 102),
        [TaskDisplayStatus.Running] = new(326, 10),
        [TaskDisplayStatus.NeedsInput] = new(326, 102),
        [TaskDisplayStatus.Failed] = new(326, 194),
        [TaskDisplayStatus.Done] = new(482, 10),
        [TaskDisplayStatus.Cancelled] = new(482, 194),
    };

    private static readonly Transition[] _transitions =
    [
        new(TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Backlog, true),
        new(TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Backlog, TaskDisplayStatus.Blocked, true),
        new(TaskDisplayStatus.Paused, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Blocked, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Queued, TaskDisplayStatus.Running, true),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.NeedsInput, true),
        new(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Done, true),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Failed, true),
        new(TaskDisplayStatus.Failed, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Queued, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Failed, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Backlog, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.NeedsConfirmation, false),
        new(TaskDisplayStatus.Failed, TaskDisplayStatus.Cancelled, false),
    ];

    static TaskStatusDiagramEdges()
    {
        AffectsRender<TaskStatusDiagramEdges>(HighlightedStatusProperty);
    }

    public TaskDisplayStatus? HighlightedStatus
    {
        get
        {
            return GetValue(HighlightedStatusProperty);
        }

        set
        {
            SetValue(HighlightedStatusProperty, value);
        }
    }

    internal static IReadOnlyList<(TaskDisplayStatus From, TaskDisplayStatus To)> CoreTransitions { get; } =
        _transitions.Where(edge => edge.Core).Select(edge => (edge.From, edge.To)).ToArray();

    internal static IReadOnlySet<TaskDisplayStatus> OutgoingTargets(TaskDisplayStatus status)
    {
        return _transitions.Where(edge => edge.From == status).Select(edge => edge.To).ToHashSet();
    }

    internal static Point PositionOf(TaskDisplayStatus status)
    {
        return _positions[status];
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Avalonia.Application.Current is not { } app)
        {
            return;
        }

        app.ActualThemeVariantChanged += OnThemeVariantChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (Avalonia.Application.Current is not { } app)
        {
            return;
        }

        app.ActualThemeVariantChanged -= OnThemeVariantChanged;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var selected = HighlightedStatus;
        var pen = selected is not null
            ? new Pen(ThemeBrushes.StatusInfo, 2.0)
            : new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.85), 1.5);
        foreach (var edge in _transitions)
        {
            if (selected is { } source ? edge.From == source : edge.Core)
            {
                DrawTransition(context, edge, pen);
            }
        }
    }

    private void OnThemeVariantChanged(object? sender, EventArgs args)
    {
        InvalidateVisual();
    }

    private static void DrawTransition(DrawingContext context, Transition edge, Pen pen)
    {
        var points = Route(edge.From, edge.To);
        for (var index = 0; index < points.Count - 1; index++)
        {
            context.DrawLine(pen, points[index], points[index + 1]);
        }

        DrawArrowhead(context, pen, points[^2], points[^1]);
    }

    internal static IReadOnlyList<Point> Route(TaskDisplayStatus from, TaskDisplayStatus to)
    {
        return (from, to) switch
        {
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Backlog) =>
                [new(67, 194), new(67, 160), new(2, 160), new(2, 32), new(8, 32),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Queued) =>
                [new(126, 212), new(150, 212), new(150, 44), new(166, 44),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Cancelled) =>
                [new(126, 224), new(541, 224), new(541, 194),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsConfirmation) =>
                [new(395, 54), new(395, 178), new(67, 178), new(67, 194),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued) =>
                [new(126, 26), new(166, 26),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Blocked) =>
                [new(126, 38), new(140, 38), new(140, 116), new(166, 116),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Queued) =>
                [new(126, 124), new(154, 124), new(154, 38), new(166, 38),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Queued) =>
                [new(225, 102), new(225, 54),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Running) =>
                [new(284, 24), new(326, 24),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsInput) =>
                [new(385, 54), new(385, 102),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Queued) =>
                [new(326, 124), new(308, 124), new(308, 36), new(284, 36),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Failed) =>
                [new(444, 38), new(460, 38), new(460, 212), new(444, 212),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Queued) =>
                [new(326, 212), new(296, 212), new(296, 46), new(284, 46),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Paused) =>
                [new(166, 32), new(146, 32), new(146, 124), new(126, 124),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Paused) =>
                [new(355, 54), new(355, 74), new(67, 74), new(67, 102),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused) =>
                [new(365, 146), new(365, 170), new(67, 170), new(67, 146),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Paused) =>
                [new(326, 226), new(67, 226), new(67, 146),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Cancelled) =>
                [new(67, 54), new(67, 74), new(541, 74), new(541, 194),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled) =>
                [new(67, 146), new(67, 170), new(541, 170), new(541, 194),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled) =>
                [new(252, 54), new(252, 74), new(541, 74), new(541, 194),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled) =>
                [new(225, 146), new(225, 170), new(541, 170), new(541, 194),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Done) =>
                [new(444, 16), new(482, 16),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Cancelled) =>
                [new(444, 26), new(470, 26), new(470, 74), new(541, 74), new(541, 194),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Cancelled) =>
                [new(444, 124), new(541, 124), new(541, 194),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Cancelled) =>
                [new(444, 216), new(482, 216),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported status transition."),
        };
    }

    private static void DrawArrowhead(DrawingContext context, Pen pen, in Point start, in Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 0.01)
        {
            return;
        }

        var ux = dx / length;
        var uy = dy / length;
        const double size = 6.5;
        const double spread = 3.5;
        var baseX = end.X - (ux * size);
        var baseY = end.Y - (uy * size);
        context.DrawLine(pen, end, new Point(baseX - (uy * spread), baseY + (ux * spread)));
        context.DrawLine(pen, end, new Point(baseX + (uy * spread), baseY - (ux * spread)));
    }

    private sealed record Transition(TaskDisplayStatus From, TaskDisplayStatus To, bool Core);
}