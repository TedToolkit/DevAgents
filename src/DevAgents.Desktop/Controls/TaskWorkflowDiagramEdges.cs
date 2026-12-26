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
    internal const double NODE_WIDTH = 116;

    internal const double NODE_HEIGHT = 50;

    public static readonly StyledProperty<TaskWorkflowProfile> ProfileProperty =
        AvaloniaProperty.Register<TaskWorkflowDiagramEdges, TaskWorkflowProfile>(nameof(Profile), TaskWorkflowProfile.CodeTdd);

    public static readonly StyledProperty<WorkflowGuideNodeId?> HighlightedNodeProperty =
        AvaloniaProperty.Register<TaskWorkflowDiagramEdges, WorkflowGuideNodeId?>(nameof(HighlightedNode));

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _codeTddPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(8, 16),
        [WorkflowGuideNodeId.Planning] = new(135, 16),
        [WorkflowGuideNodeId.AcceptanceTest] = new(262, 16),
        [WorkflowGuideNodeId.SliceTest] = new(389, 16),
        [WorkflowGuideNodeId.SliceImplement] = new(516, 16),
        [WorkflowGuideNodeId.SliceRefactor] = new(135, 118),
        [WorkflowGuideNodeId.Verification] = new(262, 118),
        [WorkflowGuideNodeId.Review] = new(389, 118),
        [WorkflowGuideNodeId.Delivery] = new(516, 118),
    };

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _documentationPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(72, 24),
        [WorkflowGuideNodeId.Planning] = new(262, 24),
        [WorkflowGuideNodeId.DocImplementation] = new(452, 24),
        [WorkflowGuideNodeId.Verification] = new(72, 132),
        [WorkflowGuideNodeId.Review] = new(262, 132),
        [WorkflowGuideNodeId.Delivery] = new(452, 132),
    };

    private static readonly Dictionary<WorkflowGuideNodeId, Point> _investigationPositions = new()
    {
        [WorkflowGuideNodeId.Validation] = new(120, 24),
        [WorkflowGuideNodeId.Investigation] = new(360, 24),
        [WorkflowGuideNodeId.Verification] = new(72, 132),
        [WorkflowGuideNodeId.Review] = new(262, 132),
        [WorkflowGuideNodeId.ReportDelivery] = new(452, 132),
    };

    private static readonly Transition[] _codeTddTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning, true),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.AcceptanceTest, true),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.SliceTest, false),
        new(WorkflowGuideNodeId.AcceptanceTest, WorkflowGuideNodeId.SliceTest, true),
        new(WorkflowGuideNodeId.SliceTest, WorkflowGuideNodeId.SliceImplement, true),
        new(WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.SliceRefactor, true),
        new(WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.Verification, false),
        new(WorkflowGuideNodeId.SliceRefactor, WorkflowGuideNodeId.Verification, true),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, true),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery, true),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.SliceImplement, false),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning, false),
    ];

    private static readonly Transition[] _documentationTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning, true),
        new(WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.DocImplementation, true),
        new(WorkflowGuideNodeId.DocImplementation, WorkflowGuideNodeId.Verification, true),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, true),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Delivery, false),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery, true),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.DocImplementation, false),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning, false),
    ];

    private static readonly Transition[] _investigationTransitions =
    [
        new(WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Investigation, true),
        new(WorkflowGuideNodeId.Investigation, WorkflowGuideNodeId.Verification, true),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.ReportDelivery, true),
        new(WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review, false),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.ReportDelivery, true),
        new(WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Investigation, false),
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

    internal static IReadOnlyList<(WorkflowGuideNodeId From, WorkflowGuideNodeId To)> CoreTransitions(TaskWorkflowProfile profile)
    {
        return TransitionsFor(profile).Where(edge => edge.Core).Select(edge => (edge.From, edge.To)).ToArray();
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
        var pen = selected is not null
            ? new Pen(ThemeBrushes.StatusInfo, 2.0)
            : new Pen(new SolidColorBrush(ThemeBrushes.GraphEdge.Color, 0.85), 1.5);
        foreach (var edge in TransitionsFor(profile))
        {
            if (selected is { } source ? edge.From == source : edge.Core)
            {
                DrawTransition(context, profile, edge, pen);
            }
        }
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
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning) => [new(124, 41), new(135, 41),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.AcceptanceTest) => [new(251, 41), new(262, 41),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.SliceTest) => [new(193, 16), new(193, 4), new(447, 4), new(447, 16),],
            (WorkflowGuideNodeId.AcceptanceTest, WorkflowGuideNodeId.SliceTest) => [new(378, 41), new(389, 41),],
            (WorkflowGuideNodeId.SliceTest, WorkflowGuideNodeId.SliceImplement) => [new(505, 41), new(516, 41),],
            (WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.SliceRefactor) =>
                [new(574, 66), new(574, 92), new(193, 92), new(193, 118),],
            (WorkflowGuideNodeId.SliceImplement, WorkflowGuideNodeId.Verification) =>
                [new(556, 66), new(556, 82), new(320, 82), new(320, 118),],
            (WorkflowGuideNodeId.SliceRefactor, WorkflowGuideNodeId.Verification) => [new(251, 143), new(262, 143),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(378, 143), new(389, 143),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery) => [new(505, 143), new(516, 143),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.SliceImplement) =>
                [new(447, 118), new(447, 102), new(538, 102), new(538, 66),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning) =>
                [new(447, 168), new(447, 196), new(74, 196), new(74, 92), new(172, 92), new(172, 66),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported CodeTdd workflow transition."),
        };
    }

    private static IReadOnlyList<Point> RouteDocumentation(WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return (from, to) switch
        {
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Planning) => [new(188, 49), new(262, 49),],
            (WorkflowGuideNodeId.Planning, WorkflowGuideNodeId.DocImplementation) => [new(378, 49), new(452, 49),],
            (WorkflowGuideNodeId.DocImplementation, WorkflowGuideNodeId.Verification) =>
                [new(510, 74), new(510, 98), new(130, 98), new(130, 132),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(188, 157), new(262, 157),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Delivery) =>
                [new(130, 182), new(130, 210), new(510, 210), new(510, 182),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Delivery) => [new(378, 157), new(452, 157),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.DocImplementation) =>
                [new(344, 132), new(344, 110), new(526, 110), new(526, 74),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Planning) => [new(320, 132), new(320, 74),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported Documentation workflow transition."),
        };
    }

    private static IReadOnlyList<Point> RouteInvestigation(WorkflowGuideNodeId from, WorkflowGuideNodeId to)
    {
        return (from, to) switch
        {
            (WorkflowGuideNodeId.Validation, WorkflowGuideNodeId.Investigation) => [new(236, 49), new(360, 49),],
            (WorkflowGuideNodeId.Investigation, WorkflowGuideNodeId.Verification) =>
                [new(418, 74), new(418, 98), new(130, 98), new(130, 132),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.Review) => [new(188, 157), new(262, 157),],
            (WorkflowGuideNodeId.Verification, WorkflowGuideNodeId.ReportDelivery) =>
                [new(130, 182), new(130, 210), new(510, 210), new(510, 182),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.ReportDelivery) => [new(378, 157), new(452, 157),],
            (WorkflowGuideNodeId.Review, WorkflowGuideNodeId.Investigation) =>
                [new(320, 132), new(320, 110), new(434, 110), new(434, 74),],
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
        context.DrawLine(pen, end, new Point(baseX - (uy * spread), baseY + (ux * spread)));
        context.DrawLine(pen, end, new Point(baseX + (uy * spread), baseY - (ux * spread)));
    }

    private sealed record Transition(WorkflowGuideNodeId From, WorkflowGuideNodeId To, bool Core);
}