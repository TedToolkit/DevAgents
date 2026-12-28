// -----------------------------------------------------------------------
// <copyright file="AgentRoleAssignmentEditor.axaml.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

using DevAgents.Desktop.ViewModels;

namespace DevAgents.Desktop.Views;

internal sealed partial class AgentRoleAssignmentEditor : UserControl
{
    private Button? _source;

    private Button? _destination;

    private Point _start;

    public AgentRoleAssignmentEditor()
    {
        InitializeComponent();
        CandidatePills.AddHandler(PointerPressedEvent, ProviderPressed, RoutingStrategies.Tunnel);
        CandidatePills.AddHandler(PointerMovedEvent, ProviderMoved, RoutingStrategies.Tunnel);
        CandidatePills.AddHandler(PointerReleasedEvent, ProviderReleased, RoutingStrategies.Tunnel);
        CandidatePills.PointerCaptureLost += (_, args) =>
        {
            if (args.Source != CandidatePills)
            {
                return;
            }

            ClearDrag();
        };
    }

    private void ProviderKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.KeyModifiers != KeyModifiers.Control || args.Key is not (Key.Left or Key.Right)
            || sender is not Button { DataContext: AgentCandidateViewModel candidate, }
            || DataContext is not AgentRoleAssignmentViewModel role)
        {
            return;
        }

        var target = role.Providers.IndexOf(candidate) + (args.Key == Key.Left ? -1 : 1);
        role.MoveProvider(candidate, target);
        args.Handled = true;
    }

    private void ProviderPressed(object? sender, PointerPressedEventArgs args)
    {
        ClearDrag();
        if (DataContext is not AgentRoleAssignmentViewModel { CanEdit: true, HasMultipleModels: true, }
            || !args.GetCurrentPoint(CandidatePills).Properties.IsLeftButtonPressed
            || args.Source is not Visual visual)
        {
            return;
        }

        _source = visual.GetSelfAndVisualAncestors().OfType<Button>()
            .FirstOrDefault(button => button.DataContext is AgentCandidateViewModel { IsConfigured: true, });
        _start = args.GetPosition(CandidatePills);
    }

    private void ProviderMoved(object? sender, PointerEventArgs args)
    {
        if (_source is null || !args.GetCurrentPoint(CandidatePills).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (args.Pointer.Captured != CandidatePills)
        {
            var delta = args.GetPosition(CandidatePills) - _start;
            if (Math.Abs(delta.X) < 5 && Math.Abs(delta.Y) < 5)
            {
                return;
            }

            // Taking capture from the button cancels the click that would open its editor.
            args.Pointer.Capture(CandidatePills);
            _source.Classes.Add("dragging");
            ToolTip.SetIsOpen(_source, false);
        }

        _destination?.Classes.Remove("destination");
        _destination = CandidatePills.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button != _source && button.DataContext is AgentCandidateViewModel { IsConfigured: true, }
                && new Rect(button.Bounds.Size).Contains(args.GetPosition(button)));
        _destination?.Classes.Add("destination");
    }

    private void ProviderReleased(object? sender, PointerReleasedEventArgs args)
    {
        var source = _source?.DataContext as AgentCandidateViewModel;
        var destination = _destination?.DataContext as AgentCandidateViewModel;
        ClearDrag();
        if (args.Pointer.Captured != CandidatePills)
        {
            return;
        }

        args.Pointer.Capture(null);
        args.Handled = true;
        if (source is null || destination is null || DataContext is not AgentRoleAssignmentViewModel role)
        {
            return;
        }

        role.MoveProvider(source, role.Providers.IndexOf(destination));
    }

    private void ClearDrag()
    {
        _source?.Classes.Remove("dragging");
        _destination?.Classes.Remove("destination");
        _source = null;
        _destination = null;
    }
}