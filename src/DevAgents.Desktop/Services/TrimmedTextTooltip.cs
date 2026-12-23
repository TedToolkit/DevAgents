// -----------------------------------------------------------------------
// <copyright file="TrimmedTextTooltip.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Services;

internal sealed class TrimmedTextTooltip : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, bool>("Enabled");

    static TrimmedTextTooltip()
    {
        EnabledProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            if (GetEnabled(control))
            {
                ToolTip.AddToolTipOpeningHandler(control, OnOpening);
            }
            else
            {
                ToolTip.RemoveToolTipOpeningHandler(control, OnOpening);
            }
        });
    }

    public static bool GetEnabled(Control control)
    {
        return control.GetValue(EnabledProperty);
    }

    public static void SetEnabled(Control control, bool value)
    {
        control.SetValue(EnabledProperty, value);
    }

    private static void OnOpening(object? sender, CancelRoutedEventArgs args)
    {
        if (sender is not Control control)
        {
            return;
        }

        var textBlocks = control is TextBlock text ? [text,] : control.GetVisualDescendants().OfType<TextBlock>();
        args.Cancel = !textBlocks.Any(block => block.TextLayout.TextLines.Any(line => line.HasCollapsed || line.HasOverflowed));
    }
}