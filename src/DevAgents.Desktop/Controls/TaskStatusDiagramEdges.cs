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
    internal const double CANVAS_WIDTH = 660;

    internal const double CANVAS_HEIGHT = 284;

    internal const double NODE_WIDTH = 118;

    internal const double NODE_HEIGHT = 44;

    public static readonly StyledProperty<TaskDisplayStatus?> HighlightedStatusProperty =
        AvaloniaProperty.Register<TaskStatusDiagramEdges, TaskDisplayStatus?>(nameof(HighlightedStatus));

    private static readonly Dictionary<TaskDisplayStatus, Point> _positions = new()
    {
        [TaskDisplayStatus.Backlog] = new(28, 14),
        [TaskDisplayStatus.Paused] = new(28, 114),
        [TaskDisplayStatus.NeedsConfirmation] = new(28, 214),
        [TaskDisplayStatus.Queued] = new(194, 14),
        [TaskDisplayStatus.Blocked] = new(194, 114),
        [TaskDisplayStatus.Running] = new(360, 14),
        [TaskDisplayStatus.NeedsInput] = new(360, 114),
        [TaskDisplayStatus.Failed] = new(360, 214),
        [TaskDisplayStatus.Done] = new(526, 14),
        [TaskDisplayStatus.Cancelled] = new(526, 214),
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

    internal static IReadOnlyList<(TaskDisplayStatus From, TaskDisplayStatus To)> AllTransitions { get; } =
        _transitions.Select(edge => (edge.From, edge.To)).ToArray();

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
        if (selected is null)
        {
            var corePen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.88), 1.6);
            var secondaryPen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.36), 1.15);
            foreach (var edge in _transitions)
            {
                if (!edge.Core)
                {
                    DrawTransition(context, edge, secondaryPen);
                }
            }

            foreach (var edge in _transitions)
            {
                if (edge.Core)
                {
                    DrawTransition(context, edge, corePen);
                }
            }

            return;
        }

        var dimmedPen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.16), 1.1);
        var highlightPen = new Pen(ThemeBrushes.StatusInfo, 2.1);
        foreach (var edge in _transitions)
        {
            if (edge.From != selected.Value)
            {
                DrawTransition(context, edge, dimmedPen);
            }
        }

        foreach (var edge in _transitions)
        {
            if (edge.From == selected.Value)
            {
                DrawTransition(context, edge, highlightPen);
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
                [new(42, 214), new(42, 180), new(8, 180), new(8, 36), new(28, 36),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Queued) =>
                [new(146, 224), new(164, 224), new(164, 48), new(194, 48),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Cancelled) =>
                [new(87, 258), new(87, 276), new(585, 276), new(585, 258),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsConfirmation) =>
                [new(360, 48), new(352, 48), new(352, 192), new(87, 192), new(87, 214),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued) =>
                [new(146, 26), new(194, 26),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Blocked) =>
                [new(146, 40), new(158, 40), new(158, 126), new(194, 126),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Queued) =>
                [new(146, 130), new(172, 130), new(172, 42), new(194, 42),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Queued) =>
                [new(253, 114), new(253, 58),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Running) =>
                [new(312, 24), new(360, 24),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsInput) =>
                [new(419, 58), new(419, 114),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Queued) =>
                [new(360, 130), new(336, 130), new(336, 36), new(312, 36),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Failed) =>
                [new(478, 44), new(498, 44), new(498, 224), new(478, 224),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Queued) =>
                [new(360, 224), new(324, 224), new(324, 48), new(312, 48),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Paused) =>
                [new(194, 34), new(178, 34), new(178, 138), new(146, 138),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Paused) =>
                [new(374, 58), new(374, 76), new(87, 76), new(87, 114),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused) =>
                [new(360, 144), new(346, 144), new(346, 174), new(110, 174), new(110, 158),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Paused) =>
                [new(360, 236), new(346, 236), new(346, 184), new(64, 184), new(64, 158),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Cancelled) =>
                [new(87, 58), new(87, 68), new(540, 68), new(540, 214),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled) =>
                [new(87, 158), new(87, 166), new(554, 166), new(554, 214),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled) =>
                [new(274, 58), new(274, 84), new(568, 84), new(568, 214),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled) =>
                [new(253, 158), new(253, 200), new(582, 200), new(582, 214),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Done) =>
                [new(478, 24), new(526, 24),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Cancelled) =>
                [new(478, 34), new(508, 34), new(508, 206), new(596, 206), new(596, 214),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Cancelled) =>
                [new(478, 136), new(610, 136), new(610, 214),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Cancelled) =>
                [new(478, 236), new(526, 236),],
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