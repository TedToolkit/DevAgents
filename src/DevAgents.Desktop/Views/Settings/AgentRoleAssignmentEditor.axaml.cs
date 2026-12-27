// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop.Controls;
using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class AgentRoleAssignmentEditor : UserControl
{
    private const double DRAG_THRESHOLD_PX = 5;

    private WorkspaceFlyout? _flyout;

    private Border? _dragSourceBorder;

    private AgentCandidateViewModel? _dragCandidate;

    private Point _dragStartPosition;

    private Point _dragGrabOffset;

    private bool _isDragging;

    private Border? _dragGhost;

    private Border? _insertionBar;

    private int _insertionSlot = -1;

    public AgentRoleAssignmentEditor()
    {
        InitializeComponent();
    }

    private void AddFallbackClicked(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not AgentRoleAssignmentViewModel viewModel || viewModel.AddFallbackCandidate() is not { } added)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (FindPillBorderForCandidate(added) is not { } pill)
            {
                return;
            }

            ShowCandidateFlyout(pill, added);
        }, DispatcherPriority.Loaded);
    }

    private void RemoveCandidateClicked(object? sender, RoutedEventArgs args)
    {
        if (sender is not Control { DataContext: AgentCandidateViewModel candidate, }
            || DataContext is not AgentRoleAssignmentViewModel viewModel)
        {
            return;
        }

        viewModel.RemoveCandidate(candidate);
        _flyout?.Hide();
    }

    private void CandidatePillPointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (sender is not Border { DataContext: AgentCandidateViewModel candidate, } border)
        {
            return;
        }

        var point = args.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragSourceBorder = border;
        _dragCandidate = candidate;
        _dragStartPosition = point.Position;
        _dragGrabOffset = args.GetPosition(border);
        _isDragging = false;
        _insertionSlot = -1;
        args.Pointer.Capture(border);
    }

    private void CandidatePillPointerMoved(object? sender, PointerEventArgs args)
    {
        if (_dragSourceBorder is null || _dragCandidate is null
            || DataContext is not AgentRoleAssignmentViewModel viewModel
            || !viewModel.CanReorderCandidates)
        {
            return;
        }

        var position = args.GetPosition(this);
        if (!_isDragging)
        {
            var delta = position - _dragStartPosition;
            if (Math.Sqrt((delta.X * delta.X) + (delta.Y * delta.Y)) < DRAG_THRESHOLD_PX)
            {
                return;
            }

            BeginDragVisuals(_dragSourceBorder, _dragCandidate);
        }

        UpdateDragVisuals(args.GetPosition(DragOverlay), viewModel);
    }

    private void CandidatePillPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (sender is not Border border || _dragSourceBorder != border)
        {
            return;
        }

        var candidate = _dragCandidate;
        var wasDragging = _isDragging;
        var slot = _insertionSlot;

        args.Pointer.Capture(null);
        ClearDragState();

        if (candidate is null || DataContext is not AgentRoleAssignmentViewModel viewModel)
        {
            return;
        }

        if (wasDragging)
        {
            var fromIndex = viewModel.Candidates.IndexOf(candidate);
            if (fromIndex >= 0 && slot >= 0 && slot != fromIndex && slot != fromIndex + 1)
            {
                var targetIndex = slot > fromIndex ? slot - 1 : slot;
                viewModel.MoveCandidate(fromIndex, targetIndex);
            }

            return;
        }

        ShowCandidateFlyout(border, candidate);
    }

    private void CandidatePillPointerCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        ClearDragState();
    }

    private void BeginDragVisuals(Border sourceBorder, AgentCandidateViewModel candidate)
    {
        _isDragging = true;
        _flyout?.Hide();
        ToolTip.SetIsOpen(sourceBorder, false);
        sourceBorder.Classes.Add("dragging");

        var ghost = new Border()
        {
            Child = new StackPanel()
            {
                Spacing = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new RuntimeBrandLogo()
                    {
                        Runtime = candidate.Runtime,
                        Width = 16,
                        Height = 16,
                        HorizontalAlignment = HorizontalAlignment.Center,
                    },
                    new TextBlock()
                    {
                        Text = candidate.ShortModelLabel,
                        FontSize = 11,
                        FontWeight = FontWeight.Medium,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center,
                        MaxWidth = 74,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                },
            },
        };
        ghost.Classes.Add("agentDragGhost");

        var bar = new Border()
        {
            Width = 3,
            CornerRadius = new(1.5),
            IsVisible = false,
        };
        bar.Bind(BackgroundProperty, bar.GetResourceObservable("ActionPrimaryBrush"));

        _dragGhost = ghost;
        _insertionBar = bar;
        DragOverlay.Children.Clear();
        DragOverlay.Children.Add(bar);
        DragOverlay.Children.Add(ghost);
    }

    private void UpdateDragVisuals(in Point positionInOverlay, AgentRoleAssignmentViewModel viewModel)
    {
        if (_dragGhost is not null)
        {
            Canvas.SetLeft(_dragGhost, positionInOverlay.X - _dragGrabOffset.X);
            Canvas.SetTop(_dragGhost, positionInOverlay.Y - _dragGrabOffset.Y);
        }

        if (_dragCandidate is null || _insertionBar is null)
        {
            return;
        }

        var placement = FindInsertionPosition(positionInOverlay, viewModel);
        if (placement is not { } target)
        {
            _insertionSlot = -1;
            _insertionBar.IsVisible = false;
            return;
        }

        _insertionSlot = target.Slot;
        var fromIndex = viewModel.Candidates.IndexOf(_dragCandidate);
        if (target.Slot == fromIndex || target.Slot == fromIndex + 1)
        {
            _insertionBar.IsVisible = false;
            return;
        }

        Canvas.SetLeft(_insertionBar, target.BarX);
        Canvas.SetTop(_insertionBar, target.BarTop);
        _insertionBar.Height = target.BarHeight;
        _insertionBar.IsVisible = true;
    }

    private (int Slot, double BarX, double BarTop, double BarHeight)? FindInsertionPosition(
        in Point positionInOverlay, AgentRoleAssignmentViewModel viewModel)
    {
        var pills = new List<(int Index, Rect Bounds)>();
        foreach (var pill in GetRenderedPillBorders())
        {
            if (pill.DataContext is not AgentCandidateViewModel candidate
                || pill.TranslatePoint(default, DragOverlay) is not { } origin)
            {
                continue;
            }

            var index = viewModel.Candidates.IndexOf(candidate);
            if (index >= 0)
            {
                pills.Add((index, new Rect(origin, pill.Bounds.Size)));
            }
        }

        if (pills.Count == 0)
        {
            return null;
        }

        var pointerY = positionInOverlay.Y;
        var closestRowY = pills
            .OrderBy(item => Math.Abs(pointerY - item.Bounds.Center.Y))
            .First()
            .Bounds.Center.Y;
        var rowPills = pills
            .Where(item => Math.Abs(item.Bounds.Center.Y - closestRowY) < 20)
            .OrderBy(item => item.Bounds.Left)
            .ToArray();

        if (rowPills.Length == 0)
        {
            return null;
        }

        for (var i = 0; i < rowPills.Length; i++)
        {
            var current = rowPills[i];
            if (positionInOverlay.X < current.Bounds.Center.X)
            {
                var x = i == 0
                    ? current.Bounds.Left - 5
                    : (rowPills[i - 1].Bounds.Right + current.Bounds.Left - 3) * 0.5;
                return (current.Index, x, current.Bounds.Top + 2, Math.Max(20, current.Bounds.Height - 4));
            }
        }

        var last = rowPills[^1];
        return (last.Index + 1, last.Bounds.Right + 3, last.Bounds.Top + 2, Math.Max(20, last.Bounds.Height - 4));
    }

    private void ClearDragState()
    {
        _dragSourceBorder?.Classes.Remove("dragging");
        _dragSourceBorder = null;
        _dragCandidate = null;
        _dragGhost = null;
        _insertionBar = null;
        _insertionSlot = -1;
        _isDragging = false;
        DragOverlay.Children.Clear();
    }

    private Border? FindPillBorderForCandidate(AgentCandidateViewModel candidate)
    {
        return GetRenderedPillBorders().FirstOrDefault(border => ReferenceEquals(border.DataContext, candidate));
    }

    private IEnumerable<Border> GetRenderedPillBorders()
    {
        return CandidatePills.GetVisualDescendants()
            .OfType<Border>()
            .Where(border => border.Classes.Contains("agentCandidatePill"));
    }

    private void ShowCandidateFlyout(Control anchor, AgentCandidateViewModel candidate)
    {
        if (this.FindResource("CandidateFlyoutTemplate") is not IDataTemplate template)
        {
            return;
        }

        _flyout?.Hide();

        var flyout = new WorkspaceFlyout()
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsCompact = false,
            Content = new ContentControl()
            {
                Content = candidate,
                ContentTemplate = template,
            },
        };
        flyout.Closed += (_, _) =>
        {
            if (!ReferenceEquals(_flyout, flyout))
            {
                return;
            }

            _flyout = null;
        };
        _flyout = flyout;
        flyout.ShowAt(anchor);
    }
}