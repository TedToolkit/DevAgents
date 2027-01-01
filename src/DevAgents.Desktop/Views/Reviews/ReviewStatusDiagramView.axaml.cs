// -----------------------------------------------------------------------
// <copyright file="ReviewStatusDiagramView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewStatusDiagramView : UserControl
{
    public static readonly StyledProperty<ReviewExecutionStatus?> CurrentStatusProperty =
        AvaloniaProperty.Register<ReviewStatusDiagramView, ReviewExecutionStatus?>(nameof(CurrentStatus));

    public static readonly StyledProperty<IReadOnlyList<ReviewStatusChoice>?> StatusCountsProperty =
        AvaloniaProperty.Register<ReviewStatusDiagramView, IReadOnlyList<ReviewStatusChoice>?>(nameof(StatusCounts));

    private static readonly ReviewExecutionStatus[] _statuses = Enum.GetValues<ReviewExecutionStatus>();

    private readonly StatusDiagramNodes<ReviewExecutionStatus> _nodes;

    public ReviewStatusDiagramView()
    {
        _nodes = new(UpdateInspection);
        InitializeComponent();
        BuildNodes();
        UpdateInspection();
    }

    public ReviewExecutionStatus? CurrentStatus
    {
        get
        {
            return GetValue(CurrentStatusProperty);
        }

        set
        {
            SetValue(CurrentStatusProperty, value);
        }
    }

    public IReadOnlyList<ReviewStatusChoice>? StatusCounts
    {
        get
        {
            return GetValue(StatusCountsProperty);
        }

        set
        {
            SetValue(StatusCountsProperty, value);
        }
    }

    internal ReviewExecutionStatus? InspectedStatus
    {
        get
        {
            return _nodes.InspectedStatus ?? CurrentStatus;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == CurrentStatusProperty)
        {
            _nodes.Pin(null);
        }
        else if (change.Property == StatusCountsProperty)
        {
            _nodes.UpdateCounts(StatusCounts);
        }
    }

    private static Button CreateButton(MaterialIcon icon, TextBlock label, Border badge)
    {
        label.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
        var row = new Grid()
        {
            ColumnDefinitions = new("Auto,*,Auto"),
            ColumnSpacing = 5,
            Children = { icon, label, badge, },
        };
        Grid.SetColumn(label, 1);
        Grid.SetColumn(badge, 2);

        return new()
        {
            Width = ReviewStatusDiagramEdges.NODE_WIDTH,
            Height = ReviewStatusDiagramEdges.NODE_HEIGHT,
            Content = row,
        };
    }

    private void BuildNodes()
    {
        foreach (var status in _statuses)
        {
            var button = _nodes.Add(new ReviewStatusChoice(status, 0), CreateButton);
            var position = ReviewStatusDiagramEdges.PositionOf(status);
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
            NodeCanvas.Children.Add(button);
        }

        _nodes.UpdateCounts(StatusCounts);
    }

    private void UpdateInspection()
    {
        var active = InspectedStatus;
        var reachable = active is { } selected ? ReviewStatusDiagramEdges.OutgoingTargets(selected) : null;
        DiagramEdges.HighlightedStatus = active;
        _nodes.Highlight(active, reachable);

        var focus = active ?? ReviewExecutionStatus.Idle;
        InspectedStatusIcon.Kind = ReviewStatusPresentation.Icon(focus);
        InspectedStatusIcon.Foreground = ReviewStatusPresentation.Brush(focus);
        InspectedStatusTitle.Text = ReviewStatusPresentation.Text(focus);
        InspectedStatusDescription.Text = ReviewStatusPresentation.Description(focus);
        InspectedStatusActions.Text = ReviewStatusPresentation.ActionsHint(focus);
    }
}