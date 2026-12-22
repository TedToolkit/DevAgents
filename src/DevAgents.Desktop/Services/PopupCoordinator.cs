// -----------------------------------------------------------------------
// <copyright file="PopupCoordinator.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls.Primitives;

namespace DevAgents.Desktop.Services;

internal static class PopupCoordinator
{
    private static WeakReference<PopupFlyoutBase>? _active;

    public static void Register(FlyoutBase? flyout)
    {
        if (flyout is not PopupFlyoutBase popup)
        {
            return;
        }

        popup.OverlayDismissEventPassThrough = true;
        popup.Opening += OnOpening;
        popup.Closed += OnClosed;
    }

    public static void CloseActive()
    {
        if (_active?.TryGetTarget(out var popup) == true)
        {
            popup.Hide();
        }

        _active = null;
    }

    private static void OnOpening(object? sender, EventArgs args)
    {
        if (sender is not PopupFlyoutBase popup)
        {
            return;
        }

        if (_active?.TryGetTarget(out var previous) == true && !ReferenceEquals(previous, popup))
        {
            previous.Hide();
        }

        _active = new(popup);
    }

    private static void OnClosed(object? sender, EventArgs args)
    {
        if (_active?.TryGetTarget(out var popup) != true || !ReferenceEquals(popup, sender))
        {
            return;
        }

        _active = null;
    }
}