// -----------------------------------------------------------------------
// <copyright file="TaskGraphEdges.cs" company="TedToolkit">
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

internal sealed class TaskGraphEdges : Control
{
    public static readonly StyledProperty<IReadOnlyList<TaskGraphEdge>?> EdgesProperty =
        AvaloniaProperty.Register<TaskGraphEdges, IReadOnlyList<TaskGraphEdge>?>(nameof(Edges));

    static TaskGraphEdges()
    {
        AffectsRender<TaskGraphEdges>(EdgesProperty);
    }

    public IReadOnlyList<TaskGraphEdge>? Edges
    {
        get
        {
            return GetValue(EdgesProperty);
        }

        set
        {
            SetValue(EdgesProperty, value);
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

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var pen = new Pen(ThemeBrushes.GraphEdge, 1.5);
        foreach (var edge in Edges ?? [])
        {
            var midX = (edge.Start.X + edge.End.X) / 2;
            var first = new Point(midX, edge.Start.Y);
            var second = new Point(midX, edge.End.Y);
            context.DrawLine(pen, edge.Start, first);
            context.DrawLine(pen, first, second);
            context.DrawLine(pen, second, edge.End);
            context.DrawLine(pen, edge.End, new Point(edge.End.X - 7, edge.End.Y - 4));
            context.DrawLine(pen, edge.End, new Point(edge.End.X - 7, edge.End.Y + 4));
        }
    }

    private void OnThemeVariantChanged(object? sender, EventArgs args)
    {
        InvalidateVisual();
    }
}