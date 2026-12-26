// -----------------------------------------------------------------------
// <copyright file="TaskWorkflowDiagramView.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Controls;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

using Material.Icons;
using Material.Icons.Avalonia;

namespace DevAgents.Desktop.Views;

internal sealed partial class TaskWorkflowDiagramView : UserControl
{
    public static readonly StyledProperty<TaskWorkflowProfile?> CurrentProfileProperty =
        AvaloniaProperty.Register<TaskWorkflowDiagramView, TaskWorkflowProfile?>(nameof(CurrentProfile));

    private readonly Dictionary<WorkflowGuideNodeId, Button> _nodes = [];

    private TaskWorkflowProfile _selectedProfile = TaskWorkflowProfile.CodeTdd;

    private WorkflowGuideNodeId? _pinnedNode;

    private WorkflowGuideNodeId? _hoveredNode;

    public TaskWorkflowDiagramView()
    {
        InitializeComponent();
        SelectProfile(TaskWorkflowProfile.CodeTdd);
    }

    public TaskWorkflowProfile? CurrentProfile
    {
        get
        {
            return GetValue(CurrentProfileProperty);
        }

        set
        {
            SetValue(CurrentProfileProperty, value);
        }
    }

    internal TaskWorkflowProfile SelectedProfile
    {
        get
        {
            return _selectedProfile;
        }
    }

    internal WorkflowGuideNodeId? InspectedNode
    {
        get
        {
            return _hoveredNode ?? _pinnedNode;
        }
    }

    internal void SelectProfile(TaskWorkflowProfile profile)
    {
        _selectedProfile = profile;
        _pinnedNode = null;
        _hoveredNode = null;
        DiagramEdges.Profile = profile;
        CodeTddProfileButton.Classes.Set("active", profile == TaskWorkflowProfile.CodeTdd);
        DocumentationProfileButton.Classes.Set("active", profile == TaskWorkflowProfile.Documentation);
        InvestigationProfileButton.Classes.Set("active", profile == TaskWorkflowProfile.Investigation);
        ProfileSummaryText.Text = ProfileSummaryFor(profile);
        BuildNodes();
        UpdateInspection();
    }

    internal void InspectNode(WorkflowGuideNodeId? node)
    {
        _pinnedNode = node;
        UpdateInspection();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != CurrentProfileProperty || CurrentProfile is not { } profile)
        {
            return;
        }

        SelectProfile(profile);
    }

    private void CodeTddProfileClicked(object? sender, RoutedEventArgs args)
    {
        SelectProfile(TaskWorkflowProfile.CodeTdd);
    }

    private void DocumentationProfileClicked(object? sender, RoutedEventArgs args)
    {
        SelectProfile(TaskWorkflowProfile.Documentation);
    }

    private void InvestigationProfileClicked(object? sender, RoutedEventArgs args)
    {
        SelectProfile(TaskWorkflowProfile.Investigation);
    }

    private void BuildNodes()
    {
        NodeCanvas.Children.Clear();
        _nodes.Clear();

        var groupBounds = TaskWorkflowDiagramEdges.SliceGroupBoundsFor(_selectedProfile);
        var sliceGroupBox = new Border()
        {
            Width = groupBounds.Width,
            Height = groupBounds.Height,
            CornerRadius = new(8),
            BorderThickness = new(1.2),
            BorderBrush = new SolidColorBrush(ThemeBrushes.StatusInfo.Color, 0.45),
            Background = new SolidColorBrush(ThemeBrushes.StatusInfo.Color, 0.05),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(sliceGroupBox, groupBounds.X);
        Canvas.SetTop(sliceGroupBox, groupBounds.Y);
        NodeCanvas.Children.Add(sliceGroupBox);

        var sliceLabel = new TextBlock()
        {
            Text = Localization.Tasks.WorkflowSliceGroupBadge,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Foreground = ThemeBrushes.StatusInfo,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(sliceLabel, groupBounds.X + 10);
        Canvas.SetTop(sliceLabel, groupBounds.Y + 4);
        NodeCanvas.Children.Add(sliceLabel);

        foreach (var node in TaskWorkflowDiagramEdges.NodesFor(_selectedProfile))
        {
            var spec = DescribeNode(_selectedProfile, node);
            var icon = new MaterialIcon()
            {
                Kind = spec.Icon,
                Foreground = spec.IsHarness ? ThemeBrushes.StatusSuccess : ThemeBrushes.StatusInfo,
                Width = 15,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var title = new TextBlock()
            {
                Text = spec.Title,
                FontSize = 11.5,
                FontWeight = FontWeight.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var header = new Grid()
            {
                ColumnDefinitions = new("Auto,*"),
                ColumnSpacing = 5,
                Children = { icon, title, },
            };
            Grid.SetColumn(title, 1);

            var actor = new TextBlock()
            {
                Text = spec.ShortActor,
                FontSize = 10,
                Foreground = ThemeBrushes.StatusNeutral,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            var stack = new StackPanel()
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
                Children = { header, actor, },
            };

            var button = new Button()
            {
                Width = TaskWorkflowDiagramEdges.NODE_WIDTH,
                Height = TaskWorkflowDiagramEdges.NODE_HEIGHT,
                Padding = new(8, 5),
                Content = stack,
                Tag = node,
            };
            button.Classes.Add("statusDiagramNode");
            button.PointerEntered += (_, _) =>
            {
                _hoveredNode = node;
                UpdateInspection();
            };
            button.PointerExited += (_, _) =>
            {
                if (_hoveredNode != node)
                {
                    return;
                }

                _hoveredNode = null;
                UpdateInspection();
            };
            button.Click += (_, _) =>
            {
                _pinnedNode = _pinnedNode == node ? null : node;
                UpdateInspection();
            };

            var position = TaskWorkflowDiagramEdges.PositionOf(_selectedProfile, node);
            Canvas.SetLeft(button, position.X);
            Canvas.SetTop(button, position.Y);
            NodeCanvas.Children.Add(button);
            _nodes[node] = button;
        }
    }

    private void UpdateInspection()
    {
        var active = InspectedNode;
        var reachable = active is { } selected
            ? TaskWorkflowDiagramEdges.OutgoingTargets(_selectedProfile, selected)
            : null;
        DiagramEdges.HighlightedNode = active;
        foreach (var (node, button) in _nodes)
        {
            button.Classes.Set("active", node == active);
            button.Classes.Set("reachable", reachable?.Contains(node) == true);
        }

        var focus = active ?? WorkflowGuideNodeId.Validation;
        var spec = DescribeNode(_selectedProfile, focus);
        InspectedStageIcon.Kind = spec.Icon;
        InspectedStageIcon.Foreground = spec.IsHarness ? ThemeBrushes.StatusSuccess : ThemeBrushes.StatusInfo;
        InspectedStageTitle.Text = spec.Title;
        InspectedStageActor.Text = spec.ActorBadge;
        InspectedStageDescription.Text = spec.Description;
        InspectedStageDetails.Text = spec.Details;
    }

    private static string ProfileSummaryFor(TaskWorkflowProfile profile)
    {
        return profile switch
        {
            TaskWorkflowProfile.CodeTdd => Localization.Tasks.WorkflowProfileCodeTddSummary,
            TaskWorkflowProfile.Documentation => Localization.Tasks.WorkflowProfileDocumentationSummary,
            TaskWorkflowProfile.Investigation => Localization.Tasks.WorkflowProfileInvestigationSummary,
            _ => "",
        };
    }

    private static NodeSpec DescribeNode(TaskWorkflowProfile profile, WorkflowGuideNodeId node)
    {
        return node switch
        {
            WorkflowGuideNodeId.Validation => new(
                Localization.Tasks.StageValidation,
                MaterialIconKind.ClipboardCheckOutline,
                false,
                Localization.Tasks.WorkflowActorHarnessOrValidation,
                Localization.Tasks.WorkflowActorHarnessOrValidationFull,
                Localization.Tasks.StageDescValidation,
                Localization.Tasks.WorkflowNodeDetailsValidation),
            WorkflowGuideNodeId.Planning => new(
                Localization.Tasks.WorkflowNodePlanning,
                MaterialIconKind.FormatListChecks,
                false,
                Localization.Tasks.WorkflowActorPlanner,
                Localization.Tasks.WorkflowActorPlannerFull,
                Localization.Tasks.StageDescPlanning,
                profile == TaskWorkflowProfile.Documentation
                    ? Localization.Tasks.WorkflowNodeDetailsPlanningDoc
                    : Localization.Tasks.WorkflowNodeDetailsPlanningCode),
            WorkflowGuideNodeId.AcceptanceTest => new(
                Localization.Tasks.WorkflowNodeAcceptanceTest,
                MaterialIconKind.FlaskOutline,
                false,
                Localization.Tasks.WorkflowActorDeveloperConditional,
                Localization.Tasks.WorkflowActorDeveloperConditionalFull,
                Localization.Tasks.WorkflowNodeDescAcceptanceTest,
                Localization.Tasks.WorkflowNodeDetailsAcceptanceTest),
            WorkflowGuideNodeId.SliceTest => new(
                Localization.Tasks.WorkflowNodeSliceTest,
                MaterialIconKind.FlaskOutline,
                false,
                Localization.Tasks.WorkflowActorDeveloper,
                Localization.Tasks.WorkflowActorDeveloperTestsFull,
                Localization.Tasks.StageDescTest,
                Localization.Tasks.WorkflowNodeDetailsSliceTest),
            WorkflowGuideNodeId.SliceImplement => new(
                Localization.Tasks.WorkflowNodeSliceImplement,
                MaterialIconKind.CodeBraces,
                false,
                Localization.Tasks.WorkflowActorDeveloper,
                Localization.Tasks.WorkflowActorDeveloperCodeFull,
                Localization.Tasks.StageDescImplementation,
                Localization.Tasks.WorkflowNodeDetailsSliceImplement),
            WorkflowGuideNodeId.SliceRefactor => new(
                Localization.Tasks.WorkflowNodeSliceRefactor,
                MaterialIconKind.WrenchOutline,
                false,
                Localization.Tasks.WorkflowActorDeveloperConditional,
                Localization.Tasks.WorkflowActorDeveloperConditionalFull,
                Localization.Tasks.StageDescRefactoring,
                Localization.Tasks.WorkflowNodeDetailsSliceRefactor),
            WorkflowGuideNodeId.DocImplementation => new(
                Localization.Tasks.WorkflowNodeDocImplement,
                MaterialIconKind.FileDocumentEditOutline,
                false,
                Localization.Tasks.WorkflowActorDeveloper,
                Localization.Tasks.WorkflowActorDeveloperDocFull,
                Localization.Tasks.WorkflowNodeDescDocImplement,
                Localization.Tasks.WorkflowNodeDetailsDocImplement),
            WorkflowGuideNodeId.Investigation => new(
                Localization.Tasks.WorkflowNodeInvestigation,
                MaterialIconKind.Telescope,
                false,
                Localization.Tasks.WorkflowActorDeveloperReadOnly,
                Localization.Tasks.WorkflowActorDeveloperReadOnlyFull,
                Localization.Tasks.WorkflowNodeDescInvestigation,
                Localization.Tasks.WorkflowNodeDetailsInvestigation),
            WorkflowGuideNodeId.Verification => new(
                Localization.Tasks.WorkflowNodeVerification,
                MaterialIconKind.ShieldCheckOutline,
                true,
                Localization.Tasks.WorkflowActorHarness,
                Localization.Tasks.WorkflowActorHarnessFull,
                Localization.Tasks.StageDescVerification,
                profile switch
                {
                    TaskWorkflowProfile.Documentation => Localization.Tasks.WorkflowNodeDetailsVerificationDoc,
                    TaskWorkflowProfile.Investigation => Localization.Tasks.WorkflowNodeDetailsVerificationInvestigation,
                    _ => Localization.Tasks.WorkflowNodeDetailsVerificationCode,
                }),
            WorkflowGuideNodeId.Review => new(
                Localization.Tasks.WorkflowNodeReview,
                MaterialIconKind.EyeCheckOutline,
                false,
                profile == TaskWorkflowProfile.CodeTdd
                    ? Localization.Tasks.WorkflowActorReviewer
                    : Localization.Tasks.WorkflowActorReviewerOptional,
                Localization.Tasks.WorkflowActorReviewerFull,
                Localization.Tasks.StageDescReview,
                Localization.Tasks.WorkflowNodeDetailsReview),
            WorkflowGuideNodeId.Delivery => new(
                Localization.Tasks.Delivery,
                MaterialIconKind.SourcePull,
                true,
                Localization.Tasks.WorkflowActorHarness,
                Localization.Tasks.WorkflowActorHarnessFull,
                Localization.Tasks.StageDescDelivery,
                Localization.Tasks.WorkflowNodeDetailsDelivery),
            WorkflowGuideNodeId.ReportDelivery => new(
                Localization.Tasks.Delivery,
                MaterialIconKind.SourcePull,
                true,
                Localization.Tasks.WorkflowActorHarness,
                Localization.Tasks.WorkflowActorHarnessFull,
                Localization.Tasks.WorkflowNodeDescReportDelivery,
                Localization.Tasks.WorkflowNodeDetailsReportDelivery),
            _ => throw new ArgumentOutOfRangeException(nameof(node), node, "Unknown workflow guide node."),
        };
    }

    private sealed record NodeSpec(
        string Title,
        MaterialIconKind Icon,
        bool IsHarness,
        string ShortActor,
        string ActorBadge,
        string Description,
        string Details);
}