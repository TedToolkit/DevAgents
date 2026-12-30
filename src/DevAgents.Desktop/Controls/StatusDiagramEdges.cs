// -----------------------------------------------------------------------
// <copyright file="StatusDiagramEdges.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

internal abstract class StatusDiagramEdges<TStatus> : Control
    where TStatus : struct, Enum
{
    public TStatus? HighlightedStatus
    {
        get;
        set
        {
            field = value;
            InvalidateVisual();
        }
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

    protected void DrawTransitions(DrawingContext context, IReadOnlyList<Transition> transitions,
        Func<TStatus, TStatus, IReadOnlyList<Point>> route)
    {
        var selected = HighlightedStatus;
        if (selected is null)
        {
            var corePen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.88), 1.6);
            var secondaryPen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.36), 1.15);
            foreach (var edge in transitions)
            {
                if (!edge.Core)
                {
                    DrawTransition(context, route(edge.From, edge.To), secondaryPen);
                }
            }

            foreach (var edge in transitions)
            {
                if (edge.Core)
                {
                    DrawTransition(context, route(edge.From, edge.To), corePen);
                }
            }

            return;
        }

        var dimmedPen = new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.16), 1.1);
        var highlightPen = new Pen(ThemeBrushes.StatusInfo, 2.1);
        foreach (var edge in transitions)
        {
            if (!EqualityComparer<TStatus>.Default.Equals(edge.From, selected.Value))
            {
                DrawTransition(context, route(edge.From, edge.To), dimmedPen);
            }
        }

        foreach (var edge in transitions)
        {
            if (EqualityComparer<TStatus>.Default.Equals(edge.From, selected.Value))
            {
                DrawTransition(context, route(edge.From, edge.To), highlightPen);
            }
        }
    }

    private void OnThemeVariantChanged(object? sender, EventArgs args)
    {
        InvalidateVisual();
    }

    private static void DrawTransition(DrawingContext context, IReadOnlyList<Point> points, Pen pen)
    {
        for (var index = 0; index < points.Count - 1; index++)
        {
            context.DrawLine(pen, points[index], points[index + 1]);
        }

        DrawArrowhead(context, pen, points[^2], points[^1]);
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

    protected sealed record Transition(TStatus From, TStatus To, bool Core);
}