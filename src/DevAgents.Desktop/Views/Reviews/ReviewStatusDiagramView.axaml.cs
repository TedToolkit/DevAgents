// -----------------------------------------------------------------------
// <copyright file="ReviewStatusDiagramView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewStatusDiagramView : UserControl
{
    public static readonly StyledProperty<ReviewExecutionStatus> CurrentStatusProperty =
        AvaloniaProperty.Register<ReviewStatusDiagramView, ReviewExecutionStatus>(
            nameof(CurrentStatus),
            defaultValue: ReviewExecutionStatus.Idle);

    public static readonly StyledProperty<IReadOnlyList<ReviewStatusChoice>?> StatusCountsProperty =
        AvaloniaProperty.Register<ReviewStatusDiagramView, IReadOnlyList<ReviewStatusChoice>?>(nameof(StatusCounts));

    private static readonly ReviewExecutionStatus[] _statuses =
    [
        ReviewExecutionStatus.Idle,
        ReviewExecutionStatus.Queued,
        ReviewExecutionStatus.Running,
        ReviewExecutionStatus.Paused,
        ReviewExecutionStatus.ReadyForTriage,
        ReviewExecutionStatus.Publishing,
        ReviewExecutionStatus.Published,
        ReviewExecutionStatus.Failed,
        ReviewExecutionStatus.Cancelled,
    ];

    private readonly StatusDiagramNodes<ReviewExecutionStatus> _nodes;

    public ReviewStatusDiagramView()
    {
        _nodes = new(UpdateInspection);
        InitializeComponent();
        BuildNodes();
        UpdateInspection();
    }

    public ReviewExecutionStatus CurrentStatus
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
        var row = new StackPanel()
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { icon, label, badge, },
        };
        return new()
        {
            Content = row,
            Padding = new(10, 6),
        };
    }

    private void BuildNodes()
    {
        foreach (var status in _statuses)
        {
            StatusNodesPanel.Children.Add(_nodes.Add(new ReviewStatusChoice(status, 0), CreateButton));
        }

        _nodes.UpdateCounts(StatusCounts);
    }

    private void UpdateInspection()
    {
        var focus = _nodes.InspectedStatus ?? CurrentStatus;
        _nodes.Highlight(focus);

        InspectedStatusIcon.Kind = ReviewStatusPresentation.Icon(focus);
        InspectedStatusIcon.Foreground = ReviewStatusPresentation.Brush(focus);
        InspectedStatusTitle.Text = ReviewStatusPresentation.Text(focus);
        InspectedStatusDescription.Text = ReviewStatusPresentation.Description(focus);
        InspectedStatusActions.Text = ReviewStatusPresentation.ActionsHint(focus);
    }
}