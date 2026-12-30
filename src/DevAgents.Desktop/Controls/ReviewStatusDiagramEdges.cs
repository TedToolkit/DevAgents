// -----------------------------------------------------------------------
// <copyright file="ReviewStatusDiagramEdges.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Controls;

/// <summary>Renders state-transition edges for the Review status flow diagram.</summary>
internal sealed class ReviewStatusDiagramEdges : StatusDiagramEdges<ReviewExecutionStatus>
{
    internal const double NODE_WIDTH = 164;

    internal const double NODE_HEIGHT = 44;

    private static readonly Dictionary<ReviewExecutionStatus, Point> _positions = new()
    {
        [ReviewExecutionStatus.Idle] = new(16, 20),
        [ReviewExecutionStatus.Queued] = new(220, 20),
        [ReviewExecutionStatus.Running] = new(424, 20),
        [ReviewExecutionStatus.Paused] = new(16, 124),
        [ReviewExecutionStatus.Failed] = new(220, 124),
        [ReviewExecutionStatus.ReadyForTriage] = new(424, 124),
        [ReviewExecutionStatus.Cancelled] = new(16, 228),
        [ReviewExecutionStatus.Published] = new(220, 228),
        [ReviewExecutionStatus.Publishing] = new(424, 228),
    };

    private static readonly Transition[] _transitions =
    [
        new(ReviewExecutionStatus.Idle, ReviewExecutionStatus.Queued, true),
        new(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running, true),
        new(ReviewExecutionStatus.Running, ReviewExecutionStatus.ReadyForTriage, true),
        new(ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Publishing, true),
        new(ReviewExecutionStatus.Publishing, ReviewExecutionStatus.Published, true),
        new(ReviewExecutionStatus.Running, ReviewExecutionStatus.Failed, true),
        new(ReviewExecutionStatus.Failed, ReviewExecutionStatus.Queued, true),
        new(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Paused, true),
        new(ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued, true),
        new(ReviewExecutionStatus.Paused, ReviewExecutionStatus.Cancelled, true),
        new(ReviewExecutionStatus.Queued, ReviewExecutionStatus.Cancelled, false),
        new(ReviewExecutionStatus.Running, ReviewExecutionStatus.Paused, false),
        new(ReviewExecutionStatus.Running, ReviewExecutionStatus.Cancelled, false),
        new(ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Queued, false),
        new(ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Cancelled, false),
        new(ReviewExecutionStatus.Failed, ReviewExecutionStatus.Cancelled, false),
        new(ReviewExecutionStatus.Published, ReviewExecutionStatus.Queued, false),
        new(ReviewExecutionStatus.Cancelled, ReviewExecutionStatus.Queued, false),
    ];

    internal static IReadOnlyList<(ReviewExecutionStatus From, ReviewExecutionStatus To)> AllTransitions { get; } =
        _transitions.Select(edge => (edge.From, edge.To)).ToArray();

    internal static IReadOnlyList<(ReviewExecutionStatus From, ReviewExecutionStatus To)> CoreTransitions { get; } =
        _transitions.Where(edge => edge.Core).Select(edge => (edge.From, edge.To)).ToArray();

    internal static IReadOnlySet<ReviewExecutionStatus> OutgoingTargets(ReviewExecutionStatus status)
    {
        return _transitions.Where(edge => edge.From == status).Select(edge => edge.To).ToHashSet();
    }

    internal static Point PositionOf(ReviewExecutionStatus status)
    {
        return _positions[status];
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        DrawTransitions(context, _transitions, Route);
    }

    internal static IReadOnlyList<Point> Route(ReviewExecutionStatus from, ReviewExecutionStatus to)
    {
        return (from, to) switch
        {
            (ReviewExecutionStatus.Idle, ReviewExecutionStatus.Queued) =>
                [new(180, 42), new(220, 42),],
            (ReviewExecutionStatus.Queued, ReviewExecutionStatus.Running) =>
                [new(384, 42), new(424, 42),],
            (ReviewExecutionStatus.Running, ReviewExecutionStatus.ReadyForTriage) =>
                [new(506, 64), new(506, 124),],
            (ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Publishing) =>
                [new(506, 168), new(506, 228),],
            (ReviewExecutionStatus.Publishing, ReviewExecutionStatus.Published) =>
                [new(424, 250), new(384, 250),],
            (ReviewExecutionStatus.Running, ReviewExecutionStatus.Failed) =>
                [new(450, 64), new(450, 98), new(352, 98), new(352, 124),],
            (ReviewExecutionStatus.Failed, ReviewExecutionStatus.Queued) =>
                [new(302, 124), new(302, 64),],
            (ReviewExecutionStatus.Queued, ReviewExecutionStatus.Paused) =>
                [new(248, 64), new(248, 86), new(98, 86), new(98, 124),],
            (ReviewExecutionStatus.Paused, ReviewExecutionStatus.Queued) =>
                [new(180, 146), new(199, 146), new(199, 54), new(220, 54),],
            (ReviewExecutionStatus.Paused, ReviewExecutionStatus.Cancelled) =>
                [new(98, 168), new(98, 228),],
            (ReviewExecutionStatus.Queued, ReviewExecutionStatus.Cancelled) =>
                [new(266, 64), new(266, 110), new(208, 110), new(208, 202), new(138, 202), new(138, 228),],
            (ReviewExecutionStatus.Running, ReviewExecutionStatus.Paused) =>
                [new(434, 64), new(434, 76), new(54, 76), new(54, 124),],
            (ReviewExecutionStatus.Running, ReviewExecutionStatus.Cancelled) =>
                [new(570, 64), new(570, 112), new(404, 112), new(404, 214), new(160, 214), new(160, 228),],
            (ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Queued) =>
                [new(424, 138), new(396, 138), new(396, 30), new(384, 30),],
            (ReviewExecutionStatus.ReadyForTriage, ReviewExecutionStatus.Cancelled) =>
                [new(458, 168), new(458, 190), new(122, 190), new(122, 228),],
            (ReviewExecutionStatus.Failed, ReviewExecutionStatus.Cancelled) =>
                [new(248, 168), new(248, 182), new(156, 182), new(156, 228),],
            (ReviewExecutionStatus.Published, ReviewExecutionStatus.Queued) =>
                [new(308, 228), new(308, 206), new(414, 206), new(414, 8), new(348, 8), new(348, 20),],
            (ReviewExecutionStatus.Cancelled, ReviewExecutionStatus.Queued) =>
                [new(16, 250), new(6, 250), new(6, 6), new(244, 6), new(244, 20),],
            _ => throw new ArgumentOutOfRangeException(nameof(from), (from, to), "Unsupported status transition."),
        };
    }
}