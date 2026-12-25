// -----------------------------------------------------------------------
// <copyright file="TrimmedTextTooltip.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DevAgents.Desktop.Services;

internal sealed class TrimmedTextTooltip : AvaloniaObject
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, bool>("Enabled");

    public static readonly AttachedProperty<bool> AutoTextProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, bool>("AutoText");

    private static readonly AttachedProperty<bool> _isAutoTipProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, bool>("IsAutoTip");

    private static readonly AttachedProperty<object?> _originalTipProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, object?>("OriginalTip");

    private static readonly AttachedProperty<bool> _hasOriginalTipProperty =
        AvaloniaProperty.RegisterAttached<TrimmedTextTooltip, Control, bool>("HasOriginalTip");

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

        AutoTextProperty.Changed.AddClassHandler<Control>((control, _) =>
        {
            if (GetAutoText(control))
            {
                control.AddHandler(InputElement.PointerEnteredEvent, OnPointerEntered, RoutingStrategies.Tunnel);
                ToolTip.AddToolTipOpeningHandler(control, OnOpening);
            }
            else
            {
                control.RemoveHandler(InputElement.PointerEnteredEvent, OnPointerEntered);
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

    public static bool GetAutoText(Control control)
    {
        return control.GetValue(AutoTextProperty);
    }

    public static void SetAutoText(Control control, bool value)
    {
        control.SetValue(AutoTextProperty, value);
    }

    private static void OnPointerEntered(object? sender, PointerEventArgs args)
    {
        if (sender is not Control control || !GetAutoText(control) || GetEnabled(control))
        {
            return;
        }

        SyncAutoToolTip(control);
    }

    private static void OnOpening(object? sender, CancelRoutedEventArgs args)
    {
        if (sender is not Control control)
        {
            return;
        }

        if (GetEnabled(control))
        {
            args.Cancel = !IsAnyTextTrimmed(control);
            return;
        }

        if (!GetAutoText(control) || SyncAutoToolTip(control) || !control.GetValue(_isAutoTipProperty))
        {
            return;
        }

        args.Cancel = true;
    }

    private static bool SyncAutoToolTip(Control control)
    {
        if (!TryGetTrimmedText(control, out var fullText))
        {
            if (control.GetValue(_isAutoTipProperty))
            {
                ToolTip.SetTip(control, null);
            }
            else if (control.GetValue(_hasOriginalTipProperty))
            {
                ToolTip.SetTip(control, control.GetValue(_originalTipProperty));
            }

            return false;
        }

        var currentTip = ToolTip.GetTip(control);
        if (currentTip is null || control.GetValue(_isAutoTipProperty))
        {
            control.SetValue(_isAutoTipProperty, true);
            ToolTip.SetTip(control, fullText);
            return true;
        }

        if (!control.GetValue(_hasOriginalTipProperty))
        {
            control.SetValue(_originalTipProperty, currentTip);
            control.SetValue(_hasOriginalTipProperty, true);
        }

        var original = control.GetValue(_originalTipProperty);
        if (original is not string originalText
            || string.Equals(originalText, fullText, StringComparison.Ordinal)
            || originalText.Contains(fullText, StringComparison.Ordinal))
        {
            return true;
        }

        ToolTip.SetTip(control, fullText + Environment.NewLine + originalText);
        return true;
    }

    private static bool IsAnyTextTrimmed(Control control)
    {
        return GetCandidateTextBlocks(control).Any(IsTextBlockTrimmed);
    }

    private static bool TryGetTrimmedText(Control control, out string fullText)
    {
        var trimmed = GetCandidateTextBlocks(control)
            .Where(IsTextBlockTrimmed)
            .Select(block => block.Text?.Trim())
            .Where(text => !string.IsNullOrWhiteSpace(text))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (trimmed.Length == 0)
        {
            fullText = "";
            return false;
        }

        fullText = string.Join(Environment.NewLine, trimmed);
        return true;
    }

    private static IEnumerable<TextBlock> GetCandidateTextBlocks(Control control)
    {
        if (control is not TextBlock text)
        {
            return control.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible);
        }

        return text.IsEffectivelyVisible ? [text,] : Array.Empty<TextBlock>();
    }

    private static bool IsTextBlockTrimmed(TextBlock block)
    {
        return block.TextLayout.TextLines.Any(line => line.HasCollapsed || line.HasOverflowed);
    }
}