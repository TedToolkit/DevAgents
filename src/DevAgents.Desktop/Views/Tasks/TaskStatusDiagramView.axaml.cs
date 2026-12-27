// -----------------------------------------------------------------------
// <copyright file="TaskStatusDiagramView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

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

    private readonly Dictionary<TaskDisplayStatus, (Button Button, Border Badge, TextBlock Count)> _nodes = [];

    private TaskDisplayStatus? _pinnedStatus;

    private TaskDisplayStatus? _hoveredStatus;

    public TaskStatusDiagramView()
    {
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
            return _hoveredStatus ?? _pinnedStatus ?? CurrentStatus;
        }
    }

    internal void InspectStatus(TaskDisplayStatus? status)
    {
        _pinnedStatus = status;
        UpdateInspection();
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
                Kind = TaskStatusPresentation.Icon(status),
                Foreground = TaskStatusPresentation.Brush(status),
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new TextBlock()
            {
                Text = TaskStatusPresentation.Text(status),
                FontSize = 11.5,
                FontWeight = Avalonia.Media.FontWeight.SemiBold,
                TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis,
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

            var row = new Grid()
            {
                ColumnDefinitions = new("Auto,*,Auto"),
                ColumnSpacing = 5,
                Children = { icon, label, badge, },
            };
            Grid.SetColumn(label, 1);
            Grid.SetColumn(badge, 2);

            var button = new Button()
            {
                Width = TaskStatusDiagramEdges.NODE_WIDTH,
                Height = TaskStatusDiagramEdges.NODE_HEIGHT,
                Content = row,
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

            var position = TaskStatusDiagramEdges.PositionOf(status);
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
            NodeCanvas.Children.Add(button);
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
                countText.Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture);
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
        var active = InspectedStatus;
        var reachable = active is { } selected ? TaskStatusDiagramEdges.OutgoingTargets(selected) : null;
        DiagramEdges.HighlightedStatus = active;
        foreach (var (status, (button, _, _)) in _nodes)
        {
            button.Classes.Set("active", status == active);
            button.Classes.Set("reachable", reachable?.Contains(status) == true);
        }

        var focus = active ?? TaskDisplayStatus.Backlog;
        InspectedStatusIcon.Kind = TaskStatusPresentation.Icon(focus);
        InspectedStatusIcon.Foreground = TaskStatusPresentation.Brush(focus);
        InspectedStatusTitle.Text = TaskStatusPresentation.Text(focus);
        InspectedStatusDescription.Text = DescriptionFor(focus);
        InspectedStatusActions.Text = ActionsFor(focus);
    }

    private static string DescriptionFor(TaskDisplayStatus status)
    {
        return status switch
        {
            TaskDisplayStatus.Backlog => Localization.Tasks.StatusFlowBacklog,
            TaskDisplayStatus.NeedsConfirmation => Localization.Tasks.ConfirmationItemsDescription,
            TaskDisplayStatus.Queued => Localization.Tasks.StatusFlowQueued,
            TaskDisplayStatus.Blocked => Localization.Tasks.StatusFlowBlocked,
            TaskDisplayStatus.Running => Localization.Tasks.StatusFlowRunning,
            TaskDisplayStatus.Delivering => Localization.Tasks.StatusFlowDelivering,
            TaskDisplayStatus.NeedsInput => Localization.Tasks.StatusFlowNeedsInput,
            TaskDisplayStatus.Paused => Localization.Tasks.StatusFlowPaused,
            TaskDisplayStatus.Failed => Localization.Tasks.StatusFlowFailed,
            TaskDisplayStatus.Done => Localization.Tasks.StatusFlowDone,
            TaskDisplayStatus.Cancelled => Localization.Tasks.StatusFlowCancelled,
            _ => "",
        };
    }

    private static string ActionsFor(TaskDisplayStatus status)
    {
        return status switch
        {
            TaskDisplayStatus.NeedsConfirmation =>
                $"{Localization.Tasks.ConfirmAndSave} → {Localization.Tasks.Backlog}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Backlog =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus} / {Localization.Tasks.Blocked}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Paused =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Blocked =>
                $"{Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Failed =>
                $"{Localization.Tasks.Start} → {Localization.Tasks.QueuedStatus}"
                + $"  ·  {Localization.Tasks.Pause} → {Localization.Tasks.Paused}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            TaskDisplayStatus.Queued or TaskDisplayStatus.Running or TaskDisplayStatus.Delivering or TaskDisplayStatus.NeedsInput =>
                $"{Localization.Tasks.Pause} → {Localization.Tasks.Paused}"
                + $"  ·  {Localization.Tasks.CancelTask} → {Localization.Tasks.Cancelled}",
            _ => "",
        };
    }
}