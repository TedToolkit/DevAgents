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
using DevAgents.Desktop.Services;

using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class ReviewStatusDiagramView : UserControl
{
    public static readonly StyledProperty<ReviewExecutionStatus> CurrentStatusProperty =
        AvaloniaProperty.Register<ReviewStatusDiagramView, ReviewExecutionStatus>(
            nameof(CurrentStatus),
            defaultValue: ReviewExecutionStatus.Idle);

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

    private readonly Dictionary<ReviewExecutionStatus, Button> _nodes = [];

    private ReviewExecutionStatus? _pinnedStatus;

    private ReviewExecutionStatus? _hoveredStatus;

    public ReviewStatusDiagramView()
    {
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

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != CurrentStatusProperty)
        {
            return;
        }

        _pinnedStatus = null;
        UpdateInspection();
    }

    private void BuildNodes()
    {
        foreach (var status in _statuses)
        {
            var icon = new MaterialIcon()
            {
                Kind = ReviewStatusPresentation.Icon(status),
                Foreground = ReviewStatusPresentation.Brush(status),
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new TextBlock()
            {
                Text = ReviewStatusPresentation.Text(status),
                FontSize = 11.5,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new StackPanel()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { icon, label, },
            };
            var button = new Button()
            {
                Content = row,
                Padding = new(10, 6),
                Tag = status,
            };
            button.Classes.Add("statusDiagramNode");
            button.PointerEntered += (_, _) =>
            {
                _hoveredStatus = status;
                UpdateInspection();
            };
            button.PointerExited += (_, _) =>
            {
                if (_hoveredStatus != status)
                {
                    return;
                }

                _hoveredStatus = null;
                UpdateInspection();
            };
            button.Click += (_, _) =>
            {
                _pinnedStatus = _pinnedStatus == status ? null : status;
                UpdateInspection();
            };

            StatusNodesPanel.Children.Add(button);
            _nodes[status] = button;
        }
    }

    private void UpdateInspection()
    {
        var focus = _hoveredStatus ?? _pinnedStatus ?? CurrentStatus;
        foreach (var (status, button) in _nodes)
        {
            button.Classes.Set("active", status == focus);
        }

        InspectedStatusIcon.Kind = ReviewStatusPresentation.Icon(focus);
        InspectedStatusIcon.Foreground = ReviewStatusPresentation.Brush(focus);
        InspectedStatusTitle.Text = ReviewStatusPresentation.Text(focus);
        InspectedStatusDescription.Text = ReviewStatusPresentation.Description(focus);
        InspectedStatusActions.Text = ReviewStatusPresentation.ActionsHint(focus);
    }
}