// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDiagramEdges.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.Controls;

/// <summary>Renders stage-transition edges for the three standard Task workflow profiles.</summary>
internal sealed class TaskWorkflowDiagramEdges : Control
{
    internal const double CANVAS_WIDTH = 720;

    internal const double CANVAS_HEIGHT = 286;

    internal const double NODE_WIDTH = 128;

    internal const double NODE_HEIGHT = 54;

    public static readonly StyledProperty<TaskWorkflowProfile> ProfileProperty =
        AvaloniaProperty.Register<TaskWorkflowDiagramEdges, TaskWorkflowProfile>(nameof(Profile), TaskWorkflowProfile.CodeTdd);

    public static readonly StyledProperty<WorkflowGuideNodeId?> HighlightedNodeProperty =
        AvaloniaProperty.Register<TaskWorkflowDiagramEdges, WorkflowGuideNodeId?>(nameof(HighlightedNode));

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _codeTddPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(8, 36),
        [WorkflowGuideNodeId.Planning] = new(152, 36),
        [WorkflowGuideNodeId.AcceptanceTest] = new(296, 36),
        [WorkflowGuideNodeId.SliceTest] = new(442, 42),
        [WorkflowGuideNodeId.SliceImplement] = new(578, 42),
        [WorkflowGuideNodeId.SliceRefactor] = new(578, 118),
        [WorkflowGuideNodeId.Verification] = new(296, 206),
        [WorkflowGuideNodeId.Review] = new(440, 206),
        [WorkflowGuideNodeId.Delivery] = new(584, 206),
    };

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _documentationPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(88, 32),
        [WorkflowGuideNodeId.Planning] = new(296, 32),
        [WorkflowGuideNodeId.DocImplementation] = new(504, 32),
        [WorkflowGuideNodeId.Verification] = new(88, 170),
        [WorkflowGuideNodeId.Review] = new(296, 170),
        [WorkflowGuideNodeId.Delivery] = new(504, 170),
    };

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _investigationPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(152, 32),
        [WorkflowGuideNodeId.Investigation] = new(440, 32),
        [WorkflowGuideNodeId.Verification] = new(88, 170),
        [WorkflowGuideNodeId.Review] = new(296, 170),
        [WorkflowGuideNodeId.ReportDelivery] = new(504, 170),
    };

    private static readonly Transition[] _codeTddTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning, EdgeKind.Core),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.AcceptanceTest, EdgeKind.Core),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.SliceTest, EdgeKind.Optional),
        new(WorkflowGuideNodeId.AcceptanceTest, WorkflowGuideNodeId.SliceTest, EdgeKind.Core),
        new(WorkflowGuideNodeId.SliceTest, WorkflowGuideNodeId.SliceImplement, EdgeKind.Core),
        new(WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.SliceRefactor, EdgeKind.Optional),
        new(WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.Verification, EdgeKind.Core),
        new(WorkflowGuideNodeId.SliceRefactor, WorkflowGuideNodeId.Verification, EdgeKind.Core),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, EdgeKind.Core),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery, EdgeKind.Core),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.SliceImplement, EdgeKind.Loop),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning, EdgeKind.Loop),
    ];

    private static readonly Transition[] _documentationTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning, EdgeKind.Core),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.DocImplementation, EdgeKind.Core),
        new(WorkflowGuideNodeId.DocImplementation, WorkflowGuideNodeId.Verification, EdgeKind.Core),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, EdgeKind.Core),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Delivery, EdgeKind.Optional),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery, EdgeKind.Core),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.DocImplementation, EdgeKind.Loop),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning, EdgeKind.Loop),
    ];

    private static readonly Transition[] _investigationTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Investigation, EdgeKind.Core),
        new(WorkflowGuideNodeId.Investigation, WorkflowGuideNodeId.Verification, EdgeKind.Core),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.ReportDelivery, EdgeKind.Core),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, EdgeKind.Optional),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.ReportDelivery, EdgeKind.Core),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Investigation, EdgeKind.Loop),
    ];

    static TaskWorkflowDiagramEdges()
    {
        AffectsRender<TaskWorkflowDiagramEdges>(ProfileProperty, HighlightedNodeProperty);
    }

    public TaskWorkflowProfile Profile
    {
        get
        {
            return GetValue(ProfileProperty);
        }

        set
        {
            SetValue(ProfileProperty, value);
        }
    }

    public WorkflowGuideNodeId? HighlightedNode
    {
        get
        {
            return GetValue(HighlightedNodeProperty);
        }

        set
        {
            SetValue(HighlightedNodeProperty, value);
        }
    }

    internal static Rect SliceGroupBoundsFor(TaskWorkflowProfile profile)
    {
        return profile switch
        {
            TaskWorkflowProfile.CodeTdd => new(432, 14, 282, 168),
            TaskWorkflowProfile.Documentation => new(494, 10, 148, 86),
            TaskWorkflowProfile.Investigation => new(430, 10, 148, 86),
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unsupported workflow profile."),
        };
    }

    internal static IReadOnlyList<WorkflowGuideNodeId> NodesFor(TaskWorkflowProfile profile)
    {
        return PositionsFor(profile).Keys.ToArray();
    }

    internal static Point PositionOf(TaskWorkflowProfile profile, WorkflowGuideNodeId node)
    {
        return PositionsFor(profile)[node];
    }

    internal static IReadOnlySet<WorkflowGuideNodeId> OutgoingTargets(TaskWorkflowProfile profile, WorkflowGuideNodeId node)
    {
        return TransitionsFor(profile).Where(edge => edge.From == node).Select(edge => edge.To).ToHashSet();
    }

    internal static IReadOnlyList<(WorkflowGuideNodeId From, WorkflowGuideNodeId To)> AllTransitions(TaskWorkflowProfile profile)
    {
        return TransitionsFor(profile).Select(edge => (edge.From, edge.To)).ToArray();
    }

    internal static IReadOnlyList<Point> Route(TaskWorkflowProfile profile, WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return profile switch
        {
            TaskWorkflowProfile.CodeTdd => RouteCodeTdd(from, to),
            TaskWorkflowProfile.Documentation => RouteDocumentation(from, to),
            TaskWorkflowProfile.Investigation => RouteInvestigation(from, to),
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unsupported workflow profile."),
        };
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
        var profile = Profile;
        var selected = HighlightedNode;
        var transitions = TransitionsFor(profile);

        if (selected is null)
        {
            foreach (var edge in transitions)
            {
                DrawTransition(context, profile, edge, CreateDefaultPen(edge.Kind));
            }

            return;
        }

        foreach (var edge in transitions)
        {
            if (edge.From != selected.Value)
            {
                DrawTransition(context, profile, edge, CreateDimmedPen(edge.Kind));
            }
        }

        foreach (var edge in transitions)
        {
            if (edge.From == selected.Value)
            {
                DrawTransition(context, profile, edge, CreateHighlightedPen(edge.Kind));
            }
        }
    }

    private static Pen CreateDefaultPen(EdgeKind kind)
    {
        return kind switch
        {
            EdgeKind.Loop => new(new SolidColorBrush(ThemeBrushes.StatusWarning.Color, 0.72), 1.4, DashStyle.Dash),
            EdgeKind.Optional => new(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.68), 1.4, DashStyle.Dash),
            _ => new(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.92), 1.7),
        };
    }

    private static Pen CreateDimmedPen(EdgeKind kind)
    {
        var dash = kind == EdgeKind.Core ? null : DashStyle.Dash;
        return new(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.25), 1.2, dash);
    }

    private static Pen CreateHighlightedPen(EdgeKind kind)
    {
        return kind switch
        {
            EdgeKind.Loop => new(ThemeBrushes.StatusWarning, 2.2, DashStyle.Dash),
            EdgeKind.Optional => new(ThemeBrushes.StatusInfo, 2.0, DashStyle.Dash),
            _ => new(ThemeBrushes.StatusInfo, 2.2),
        };
    }

    private void OnThemeVariantChanged(object? sender, EventArgs args)
    {
        InvalidateVisual();
    }

    private static Dictionary<WorkflowGuideNodeId, Point> PositionsFor(TaskWorkflowProfile profile)
    {
        return profile switch
        {
            TaskWorkflowProfile.CodeTdd => _codeTddPositions,
            TaskWorkflowProfile.Documentation => _documentationPositions,
            TaskWorkflowProfile.Investigation => _investigationPositions,
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unsupported workflow profile."),
        };
    }

    private static Transition[] TransitionsFor(TaskWorkflowProfile profile)
    {
        return profile switch
        {
            TaskWorkflowProfile.CodeTdd => _codeTddTransitions,
            TaskWorkflowProfile.Documentation => _documentationTransitions,
            TaskWorkflowProfile.Investigation => _investigationTransitions,
            _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, "Unsupported workflow profile."),
        };
    }

    private static void DrawTransition(DrawingContext context, TaskWorkflowProfile profile, Transition edge, Pen pen)
    {
        var points = Route(profile, edge.From, edge.To);
        for (var index = 0; index < points.Count - 1; index++)
        {
            context.DrawLine(pen, points[index], points[index + 1]);
        }

        DrawArrowhead(context, pen, points[^2], points[^1]);
    }

    private static IReadOnlyList<Point> RouteCodeTdd(WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return (from, to) switch
        {
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning) => [new(136, 63), new(152, 63),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.AcceptanceTest) => [new(280, 63), new(296, 63),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.SliceTest) => [new(216, 36), new(216, 10), new(506, 10), new(506, 42),],
            (WorkflowGuideNodeId.AcceptanceTest, WorkflowGuideNodeId.SliceTest) => [new(424, 69), new(442, 69),],
            (WorkflowGuideNodeId.SliceTest, WorkflowGuideNodeId.SliceImplement) => [new(570, 69), new(578, 69),],
            (WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.SliceRefactor) => [new(642, 96), new(642, 118),],
            (WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.Verification) =>
                [new(610, 96), new(610, 108), new(548, 108), new(548, 150), new(360, 150), new(360, 206),],
            (WorkflowGuideNodeId.SliceRefactor, WorkflowGuideNodeId.Verification) =>
                [new(578, 145), new(554, 145), new(554, 162), new(384, 162), new(384, 206),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(424, 233), new(440, 233),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery) => [new(568, 233), new(584, 233),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.SliceImplement) =>
                [new(504, 206), new(504, 192), new(710, 192), new(710, 69), new(706, 69),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning) =>
                [new(504, 260), new(504, 274), new(216, 274), new(216, 90),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported CodeTdd workflow transition."),
        };
    }

    private static IReadOnlyList<Point> RouteDocumentation(WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return (from, to) switch
        {
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning) => [new(216, 59), new(296, 59),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.DocImplementation) => [new(424, 59), new(504, 59),],
            (WorkflowGuideNodeId.DocImplementation, WorkflowGuideNodeId.Verification) =>
                [new(544, 86), new(544, 116), new(152, 116), new(152, 170),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(216, 197), new(296, 197),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Delivery) =>
                [new(152, 224), new(152, 252), new(568, 252), new(568, 224),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery) => [new(424, 197), new(504, 197),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.DocImplementation) =>
                [new(384, 170), new(384, 140), new(588, 140), new(588, 86),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning) => [new(344, 170), new(344, 86),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported Documentation workflow transition."),
        };
    }

    private static IReadOnlyList<Point> RouteInvestigation(WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return (from, to) switch
        {
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Investigation) => [new(280, 59), new(440, 59),],
            (WorkflowGuideNodeId.Investigation, WorkflowGuideNodeId.Verification) =>
                [new(480, 86), new(480, 118), new(152, 118), new(152, 170),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(216, 197), new(296, 197),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.ReportDelivery) =>
                [new(152, 224), new(152, 252), new(568, 252), new(568, 224),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.ReportDelivery) => [new(424, 197), new(504, 197),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Investigation) =>
                [new(360, 170), new(360, 142), new(524, 142), new(524, 86),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported Investigation workflow transition."),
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
        var arrowPen = new Pen(pen.Brush, pen.Thickness);
        context.DrawLine(arrowPen, end, new Point(baseX - (uy * spread), baseY + (ux * spread)));
        context.DrawLine(arrowPen, end, new Point(baseX + (uy * spread), baseY - (ux * spread)));
    }

    private enum EdgeKind
    {
        Core = 0,

        Optional = 1,

        Loop = 2,
    }

    private sealed record Transition(WorkflowGuideNodeId From, WorkflowGuideNodeId To, EdgeKind Kind);
}