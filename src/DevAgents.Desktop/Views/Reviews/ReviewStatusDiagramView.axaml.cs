// -----------------------------------------------------------------------
// <copyright file="ReviewStatusDiagramView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

using DevAgents.Application.Contracts.Dtos;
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

    private readonly Dictionary<ReviewExecutionStatus, (Button Button, Border Badge, TextBlock Count)> _nodes = [];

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
            _pinnedStatus = null;
            UpdateInspection();
        }
        else if (change.Property == StatusCountsProperty)
        {
            UpdateCounts();
        }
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
            var countText = new TextBlock()
            {
                FontSize = 10.5,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var badge = new Border()
            {
                IsVisible = false,
                Padding = new(4, 1),
                Child = countText,
            };
            badge.Classes.Add("metaBadge");

            var row = new StackPanel()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { icon, label, badge, },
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
            _nodes[status] = (button, badge, countText);
        }

        UpdateCounts();
    }

    private void UpdateCounts()
    {
        var counts = StatusCounts?.ToDictionary(item => item.Status, item => item.Count);
        foreach (var (status, (_, badge, countText)) in _nodes)
        {
            if (counts is not null && counts.TryGetValue(status, out var count) && count > 0)
            {
                countText.Text = count.ToString(CultureInfo.InvariantCulture);
                badge.IsVisible = true;
            }
            else
            {
                badge.IsVisible = false;
            }
        }
    }

    private void UpdateInspection()
    {
        var focus = _hoveredStatus ?? _pinnedStatus ?? CurrentStatus;
        foreach (var (status, (button, _, _)) in _nodes)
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