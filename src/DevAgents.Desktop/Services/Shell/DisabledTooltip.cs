// -----------------------------------------------------------------------
// <copyright file="DisabledTooltip.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;

namespace DevAgents.Desktop.Services;

internal sealed class DisabledTooltip : AvaloniaObject
{
    public static readonly AttachedProperty<object?> ReasonProperty =
        AvaloniaProperty.RegisterAttached<DisabledTooltip, Control, object?>("Reason");

    private static readonly AttachedProperty<IDisposable?> _overrideProperty =
        AvaloniaProperty.RegisterAttached<DisabledTooltip, Control, IDisposable?>("Override");

    static DisabledTooltip()
    {
        ReasonProperty.Changed.AddClassHandler<Control>((control, _) => Sync(control));
        InputElement.IsEffectivelyEnabledProperty.Changed.AddClassHandler<Control>((control, _) => Sync(control));
    }

    public static object? GetReason(Control control)
    {
        return control.GetValue(ReasonProperty);
    }

    public static void SetReason(Control control, object? value)
    {
        control.SetValue(ReasonProperty, value);
    }

    private static void Sync(Control control)
    {
        control.GetValue(_overrideProperty)?.Dispose();
        control.SetValue(_overrideProperty, null);

        var reason = GetReason(control);
        var hasReason = reason is string text ? !string.IsNullOrWhiteSpace(text) : reason is not null;
        if (!hasReason)
        {
            return;
        }

        if (!ToolTip.GetShowOnDisabled(control))
        {
            ToolTip.SetShowOnDisabled(control, true);
        }

        if (control.IsEffectivelyEnabled)
        {
            return;
        }

        var handle = control.SetValue(ToolTip.TipProperty, reason, BindingPriority.Animation);
        control.SetValue(_overrideProperty, handle);
    }
}