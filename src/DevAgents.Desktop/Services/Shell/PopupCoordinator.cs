// -----------------------------------------------------------------------
// <copyright file="PopupCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Services;

internal static class PopupCoordinator
{
    private static readonly List<Popup> _openPopups = [];

    private static WeakReference<PopupFlyoutBase>? _active;

    private static bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }

        ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>(OnTooltipOpening);
        Popup.IsOpenProperty.Changed.AddClassHandler<Popup>(OnPopupStateChanged);
        InputElement.PointerPressedEvent.AddClassHandler<TopLevel>(OnPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _initialized = true;
    }

    internal static PopupFlyoutBase? Active
    {
        get
        {
            return _active?.TryGetTarget(out var popup) == true ? popup : null;
        }
    }

    public static void Register(FlyoutBase? flyout)
    {
        if (flyout is not PopupFlyoutBase popup)
        {
            return;
        }

        popup.OverlayDismissEventPassThrough = true;
        popup.ShowMode = FlyoutShowMode.Standard;
        popup.Opening -= OnOpening;
        popup.Closed -= OnClosed;
        popup.Opening += OnOpening;
        popup.Closed += OnClosed;
    }

    public static void RegisterInline(Control anchor, Control content, Action? dismiss = null)
    {
        TopLevel? root = null;
        dismiss ??= () => content.IsVisible = false;
        void DismissOutside(object? sender, PointerPressedEventArgs args)
        {
            if (!content.IsVisible || root is null)
            {
                return;
            }

            var position = args.GetPosition(root);
            if (ContainsPointer(anchor, root, position) || ContainsPointer(content, root, position))
            {
                return;
            }

            dismiss();
        }

        anchor.AttachedToVisualTree += (_, _) =>
        {
            root = TopLevel.GetTopLevel(anchor);
            root?.AddHandler(InputElement.PointerPressedEvent, DismissOutside, RoutingStrategies.Tunnel, handledEventsToo: true);
        };
        anchor.DetachedFromVisualTree += (_, _) =>
        {
            root?.RemoveHandler(InputElement.PointerPressedEvent, DismissOutside);
            root = null;
            dismiss();
        };
    }

    public static void CloseActive()
    {
        ClosePopups(_openPopups.ToArray());
        Active?.Hide();
        _active = null;
    }

    private static void OnOpening(object? sender, EventArgs args)
    {
        if (sender is not PopupFlyoutBase popup)
        {
            return;
        }

        _active = new(popup);
    }

    private static void OnClosed(object? sender, EventArgs args)
    {
        if (!ReferenceEquals(Active, sender))
        {
            return;
        }

        _active = null;
    }

    private static void OnPopupStateChanged(Popup popup, AvaloniaPropertyChangedEventArgs args)
    {
        if (!popup.IsOpen)
        {
            _openPopups.Remove(popup);
            return;
        }

        if (popup.Child is ToolTip)
        {
            return;
        }

        popup.SetCurrentValue(Popup.IsLightDismissEnabledProperty, true);
        popup.SetCurrentValue(Popup.OverlayDismissEventPassThroughProperty, true);
        if (_openPopups.Contains(popup))
        {
            return;
        }

        var keep = new HashSet<Popup>();
        AddAncestors(popup, keep);
        ClosePopups(_openPopups.Where(other => !keep.Contains(other)).ToArray());
        _openPopups.Add(popup);
    }

    private static void OnTooltipOpening(Control target, CancelRoutedEventArgs args)
    {
        // The hover delay can outlive the control or its window.
        if (target.IsEffectivelyVisible && TopLevel.GetTopLevel(target) is { IsVisible: true, }
            && (!ToolTip.GetShouldUseOverlayLayer(target) || OverlayLayer.GetOverlayLayer(target) is not null))
        {
            return;
        }

        args.Cancel = true;
    }

    private static void OnPointerPressed(TopLevel sender, PointerPressedEventArgs args)
    {
        if (_openPopups.Count == 0)
        {
            return;
        }

        var topLevel = args.Source is Visual source ? TopLevel.GetTopLevel(source) ?? sender : sender;
        var position = args.GetPosition(topLevel);
        var keep = new HashSet<Popup>();
        foreach (var popup in _openPopups)
        {
            if (ContainsPointer(popup.Child, topLevel, position)
                || (KeepOnPlacementTarget(popup) && ContainsPointer(popup.PlacementTarget, topLevel, position)))
            {
                AddAncestors(popup, keep);
            }
        }

        var dismiss = _openPopups.Where(popup => !keep.Contains(popup)).ToArray();
        if (dismiss.Length == 0)
        {
            return;
        }

        // Let the input event reach the underlying control before releasing a native popup host.
        Dispatcher.UIThread.Post(() => ClosePopups(dismiss), DispatcherPriority.Input);
    }

    private static bool KeepOnPlacementTarget(Popup popup)
    {
        if (popup.Placement is PlacementMode.Pointer or PlacementMode.AnchorAndGravity)
        {
            return false;
        }

        if (popup.Child is ContextMenu || popup.Parent is ContextMenu)
        {
            return false;
        }

        return popup.PlacementTarget is Button or ComboBox or MenuItem;
    }

    private static bool ContainsPointer(Control? control, TopLevel root, in Point point)
    {
        return control is { IsEffectivelyVisible: true, } && ReferenceEquals(TopLevel.GetTopLevel(control), root)
            && control.TranslatePoint(default, root) is { } origin && new Rect(origin, control.Bounds.Size).Contains(point);
    }

    private static void AddAncestors(Popup popup, HashSet<Popup> keep)
    {
        if (!keep.Add(popup))
        {
            return;
        }

        foreach (var parent in _openPopups.Where(parent => !ReferenceEquals(parent, popup)))
        {
            if (parent.OpenedPopups.Contains(popup) || (parent.Child is { } child && popup.PlacementTarget is { } target
                    && (ReferenceEquals(target, child) || child.IsVisualAncestorOf(target))))
            {
                AddAncestors(parent, keep);
            }
        }
    }

    private static void ClosePopups(Popup[] popups)
    {
        for (var index = popups.Length - 1; index >= 0; index--)
        {
            var popup = popups[index];
            if (!popup.IsOpen)
            {
                continue;
            }

            if (popup.Parent is ContextMenu contextMenu)
            {
                contextMenu.Close();
            }
            else
            {
                popup.SetCurrentValue(Popup.IsOpenProperty, false);
            }
        }
    }
}