// -----------------------------------------------------------------------
// <copyright file="TaskStatusDiagramEdges.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    internal const double CANVAS_WIDTH = 760;

    internal const double CANVAS_HEIGHT = 284;

    internal const double NODE_WIDTH = 116;

    internal const double NODE_HEIGHT = 44;

    public static readonly StyledProperty<TaskDisplayStatus?> HighlightedStatusProperty =
        AvaloniaProperty.Register<TaskStatusDiagramEdges, TaskDisplayStatus?>(nameof(HighlightedStatus));

    private static readonly Dictionary<TaskDisplayStatus, Point> _positions = new()
    {
        [TaskDisplayStatus.Backlog] = new(18, 14),
        [TaskDisplayStatus.Paused] = new(18, 114),
        [TaskDisplayStatus.NeedsConfirmation] = new(18, 214),
        [TaskDisplayStatus.Queued] = new(166, 14),
        [TaskDisplayStatus.Blocked] = new(166, 114),
        [TaskDisplayStatus.Running] = new(314, 14),
        [TaskDisplayStatus.NeedsInput] = new(314, 114),
        [TaskDisplayStatus.Failed] = new(314, 214),
        [TaskDisplayStatus.Delivering] = new(462, 14),
        [TaskDisplayStatus.Done] = new(610, 14),
        [TaskDisplayStatus.Cancelled] = new(610, 214),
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
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Delivering, true),
        new(TaskDisplayStatus.Delivering, TaskDisplayStatus.Done, true),
        new(TaskDisplayStatus.Delivering, TaskDisplayStatus.Running, true),
        new(TaskDisplayStatus.Delivering, TaskDisplayStatus.NeedsInput, true),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Failed, true),
        new(TaskDisplayStatus.Failed, TaskDisplayStatus.Queued, true),
        new(TaskDisplayStatus.Queued, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Delivering, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Failed, TaskDisplayStatus.Paused, false),
        new(TaskDisplayStatus.Backlog, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Running, TaskDisplayStatus.Cancelled, false),
        new(TaskDisplayStatus.Delivering, TaskDisplayStatus.Cancelled, false),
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
                [new(32, 214), new(32, 180), new(6, 180), new(6, 36), new(18, 36),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Queued) =>
                [new(134, 224), new(142, 224), new(142, 48), new(166, 48),],
            (TaskDisplayStatus.NeedsConfirmation, TaskDisplayStatus.Cancelled) =>
                [new(76, 258), new(76, 276), new(668, 276), new(668, 258),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsConfirmation) =>
                [new(314, 48), new(306, 48), new(306, 192), new(76, 192), new(76, 214),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Queued) =>
                [new(134, 26), new(166, 26),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Blocked) =>
                [new(134, 40), new(138, 40), new(138, 126), new(166, 126),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Queued) =>
                [new(134, 130), new(150, 130), new(150, 42), new(166, 42),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Queued) =>
                [new(224, 114), new(224, 58),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Running) =>
                [new(282, 24), new(314, 24),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.NeedsInput) =>
                [new(372, 58), new(372, 114),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Queued) =>
                [new(314, 130), new(296, 130), new(296, 36), new(282, 36),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Delivering) =>
                [new(430, 24), new(462, 24),],
            (TaskDisplayStatus.Delivering, TaskDisplayStatus.Done) =>
                [new(578, 24), new(610, 24),],
            (TaskDisplayStatus.Delivering, TaskDisplayStatus.Running) =>
                [new(462, 40), new(430, 40),],
            (TaskDisplayStatus.Delivering, TaskDisplayStatus.NeedsInput) =>
                [new(484, 58), new(484, 126), new(430, 126),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Failed) =>
                [new(430, 48), new(446, 48), new(446, 224), new(430, 224),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Queued) =>
                [new(314, 224), new(290, 224), new(290, 48), new(282, 48),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Paused) =>
                [new(166, 34), new(156, 34), new(156, 138), new(134, 138),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Paused) =>
                [new(330, 58), new(330, 76), new(76, 76), new(76, 114),],
            (TaskDisplayStatus.Delivering, TaskDisplayStatus.Paused) =>
                [new(520, 14), new(520, 4), new(76, 4), new(76, 14),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Paused) =>
                [new(314, 144), new(300, 144), new(300, 174), new(98, 174), new(98, 158),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Paused) =>
                [new(314, 236), new(300, 236), new(300, 184), new(54, 184), new(54, 158),],
            (TaskDisplayStatus.Backlog, TaskDisplayStatus.Cancelled) =>
                [new(76, 58), new(76, 68), new(622, 68), new(622, 214),],
            (TaskDisplayStatus.Paused, TaskDisplayStatus.Cancelled) =>
                [new(76, 158), new(76, 166), new(634, 166), new(634, 214),],
            (TaskDisplayStatus.Queued, TaskDisplayStatus.Cancelled) =>
                [new(244, 58), new(244, 84), new(646, 84), new(646, 214),],
            (TaskDisplayStatus.Blocked, TaskDisplayStatus.Cancelled) =>
                [new(224, 158), new(224, 200), new(658, 200), new(658, 214),],
            (TaskDisplayStatus.Running, TaskDisplayStatus.Cancelled) =>
                [new(430, 32), new(454, 32), new(454, 206), new(670, 206), new(670, 214),],
            (TaskDisplayStatus.Delivering, TaskDisplayStatus.Cancelled) =>
                [new(536, 58), new(536, 194), new(682, 194), new(682, 214),],
            (TaskDisplayStatus.NeedsInput, TaskDisplayStatus.Cancelled) =>
                [new(430, 136), new(694, 136), new(694, 214),],
            (TaskDisplayStatus.Failed, TaskDisplayStatus.Cancelled) =>
                [new(430, 236), new(610, 236),],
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