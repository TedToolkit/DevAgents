// -----------------------------------------------------------------------
// <copyright file="TaskStatusDiagramView.axaml.cs" company="TedToolkit">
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

internal sealed partial class TaskStatusDiagramView : UserControl
{
    public static readonly StyledProperty<TaskDisplayStatus?> CurrentStatusProperty =
        AvaloniaProperty.Register<TaskStatusDiagramView, TaskDisplayStatus?>(nameof(CurrentStatus));

    public static readonly StyledProperty<IReadOnlyList<TaskStatusChoice>?> StatusCountsProperty =
        AvaloniaProperty.Register<TaskStatusDiagramView, IReadOnlyList<TaskStatusChoice>?>(nameof(StatusCounts));

    private static readonly TaskDisplayStatus[] _statuses = Enum.GetValues<TaskDisplayStatus>();

    private readonly StatusDiagramNodes<TaskDisplayStatus> _nodes;

    public TaskStatusDiagramView()
    {
        _nodes = new(UpdateInspection);
        InitializeComponent();
        BuildNodes();
        UpdateInspection();
    }

    public TaskDisplayStatus? CurrentStatus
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

    public IReadOnlyList<TaskStatusChoice>? StatusCounts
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

    internal TaskDisplayStatus? InspectedStatus
    {
        get
        {
            return _nodes.InspectedStatus ?? CurrentStatus;
        }
    }

    internal void InspectStatus(TaskDisplayStatus? status)
    {
        _nodes.Pin(status);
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
            Width = TaskStatusDiagramEdges.NODE_WIDTH,
            Height = TaskStatusDiagramEdges.NODE_HEIGHT,
            Content = row,
        };
    }

    private void BuildNodes()
    {
        foreach (var status in _statuses)
        {
            var button = _nodes.Add(new TaskStatusChoice(status, 0), CreateButton);
            var position = TaskStatusDiagramEdges.PositionOf(status);
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
            NodeCanvas.Children.Add(button);
        }

        _nodes.UpdateCounts(StatusCounts);
    }

    private void UpdateInspection()
    {
        var active = InspectedStatus;
        var reachable = active is { } selected ? TaskStatusDiagramEdges.OutgoingTargets(selected) : null;
        DiagramEdges.HighlightedStatus = active;
        _nodes.Highlight(active, reachable);

        var focus = active ?? TaskDisplayStatus.Backlog;
        InspectedStatusIcon.Kind = TaskStatusPresentation.Icon(focus);
        InspectedStatusIcon.Foreground = TaskStatusPresentation.Brush(focus);
        InspectedStatusTitle.Text = TaskStatusPresentation.Text(focus);
        InspectedStatusDescription.Text = TaskStatusPresentation.Description(focus);
        InspectedStatusActions.Text = TaskStatusPresentation.ActionsHint(focus);
    }
}