// -----------------------------------------------------------------------
// <copyright file="DesktopShortcuts.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class DesktopShortcuts
{
    private static readonly DesktopShortcutDefinition[] _definitions =
    [
        new(DesktopShortcutId.NavigateBack, "navigateBack",
            () => Localization.Shortcuts.NavigateBack,
            () => OperatingSystem.IsMacOS() ? "Meta+OemOpenBrackets" : "Alt+Left",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.NavigateForward, "navigateForward",
            () => Localization.Shortcuts.NavigateForward,
            () => OperatingSystem.IsMacOS() ? "Meta+OemCloseBrackets" : "Alt+Right",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.SearchNavigation, "searchNavigation",
            () => Localization.Shortcuts.SearchNavigation,
            () => OperatingSystem.IsMacOS() ? "Meta+K" : "Ctrl+K",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.RefreshScope, "refreshScope",
            () => Localization.Shortcuts.RefreshScope,
            () => OperatingSystem.IsMacOS() ? "Meta+R" : "F5",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.ToggleNavigation, "toggleNavigation",
            () => Localization.Shortcuts.ToggleNavigation,
            () => OperatingSystem.IsMacOS() ? "Meta+B" : "Ctrl+B",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.ToggleChat, "toggleChat",
            () => Localization.Shortcuts.ToggleChat,
            () => OperatingSystem.IsMacOS() ? "Meta+J" : "Ctrl+J",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.SendChat, "sendChat",
            () => Localization.Shortcuts.SendChat,
            () => OperatingSystem.IsMacOS() ? "Meta+Enter" : "Ctrl+Enter",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.OpenSettings, "openSettings",
            () => Localization.Shortcuts.OpenSettings,
            () => OperatingSystem.IsMacOS() ? "Meta+OemComma" : "Ctrl+OemComma",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.ShowShortcuts, "showShortcuts",
            () => Localization.Shortcuts.ShowShortcuts,
            () => OperatingSystem.IsMacOS() ? "Meta+OemQuestion" : "Ctrl+OemQuestion",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.CloseWindow, "closeWindow",
            () => Localization.Shortcuts.CloseWindow,
            () => OperatingSystem.IsMacOS() ? "Meta+W" : "Alt+F4",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.ExitApplication, "exitApplication",
            () => Localization.Shortcuts.ExitApplication,
            () => OperatingSystem.IsMacOS() ? "Meta+Q" : "Ctrl+Q",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.DismissOverlay, "dismissOverlay",
            () => Localization.Shortcuts.DismissOverlay,
            () => "Escape",
            AllowInsideTextInput: true),
        new(DesktopShortcutId.CaptureDiagnosticSnapshot, "captureDiagnosticSnapshot",
            () => Localization.Shortcuts.CaptureDiagnosticSnapshot,
            () => OperatingSystem.IsMacOS() ? "Meta+Shift+D" : "Ctrl+Shift+D",
            AllowInsideTextInput: true),
    ];

    public static KeyModifiers PrimaryModifier
    {
        get
        {
            return OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        }
    }

    public static string GetKey(DesktopShortcutId id)
    {
        return FindDefinition(id).Key;
    }

    public static string GetLabel(DesktopShortcutId id)
    {
        return FindDefinition(id).Label();
    }

    public static string GetDefaultGesture(DesktopShortcutId id)
    {
        return FindDefinition(id).DefaultGesture();
    }

    public static string GetEffectiveGesture(DesktopShortcutId id, IReadOnlyDictionary<string, string>? overrides)
    {
        var definition = FindDefinition(id);
        if (overrides is not null && overrides.TryGetValue(definition.Key, out var custom))
        {
            return custom;
        }

        return definition.DefaultGesture();
    }

    public static string GetDisplayGesture(DesktopShortcutId id, IReadOnlyDictionary<string, string>? overrides)
    {
        return FormatForDisplay(GetEffectiveGesture(id, overrides));
    }

    public static string FormatTooltip(
        string label,
        DesktopShortcutId id,
        IReadOnlyDictionary<string, string>? overrides)
    {
        var canonical = GetEffectiveGesture(id, overrides);
        if (string.IsNullOrWhiteSpace(canonical))
        {
            return label;
        }

        var display = FormatForDisplay(canonical);
        return string.IsNullOrWhiteSpace(display) ? label : $"{label} ({display})";
    }

    public static string FormatForDisplay(string? canonicalGesture)
    {
        if (string.IsNullOrWhiteSpace(canonicalGesture) || !TryParseGesture(canonicalGesture, out var key, out var modifiers))
        {
            return Localization.Shortcuts.Unassigned;
        }

        var parts = FormatDisplayParts(key, modifiers);
        return OperatingSystem.IsMacOS() && (modifiers & KeyModifiers.Meta) != 0 && parts.Count > 1
            ? string.Concat(parts)
            : string.Join('+', parts);
    }

    public static IReadOnlyList<DesktopShortcutKeyToken> BuildKeyTokens(string? canonicalGesture)
    {
        if (string.IsNullOrWhiteSpace(canonicalGesture) || !TryParseGesture(canonicalGesture, out var key, out var modifiers))
        {
            return [];
        }

        var parts = FormatDisplayParts(key, modifiers);
        var tokens = new DesktopShortcutKeyToken[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            tokens[i] = new(parts[i], i > 0);
        }

        return tokens;
    }

    public static bool TryCapture(KeyEventArgs args, out string canonicalGesture)
    {
        ArgumentNullException.ThrowIfNull(args);
        var key = ResolveKey(args, allowImePhysicalFallback: true);
        if (IsBareModifier(key))
        {
            canonicalGesture = "";
            return false;
        }

        var modifiers = NormalizeModifiers(args.KeyModifiers);
        canonicalGesture = FormatCanonical(key, modifiers);
        return !string.IsNullOrWhiteSpace(canonicalGesture);
    }

    public static bool TryParseGesture(string? canonicalGesture, out Key key, out KeyModifiers modifiers)
    {
        key = Key.None;
        modifiers = KeyModifiers.None;
        if (string.IsNullOrWhiteSpace(canonicalGesture))
        {
            return false;
        }

        var tokens = canonicalGesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return false;
        }

        for (var i = 0; i < tokens.Length - 1; i++)
        {
            switch (tokens[i].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= KeyModifiers.Control;
                    break;

                case "SHIFT":
                    modifiers |= KeyModifiers.Shift;
                    break;

                case "ALT":
                    modifiers |= KeyModifiers.Alt;
                    break;

                case "META":
                case "CMD":
                case "COMMAND":
                case "WIN":
                    modifiers |= KeyModifiers.Meta;
                    break;

                default:
                    return false;
            }
        }

        return Enum.TryParse(tokens[^1], ignoreCase: true, out key) && key != Key.None && !IsBareModifier(key);
    }

    public static DesktopShortcutId? FindConflict(
        DesktopShortcutId targetId,
        string canonicalGesture,
        IReadOnlyDictionary<string, string>? overrides)
    {
        if (string.IsNullOrWhiteSpace(canonicalGesture) || !TryParseGesture(canonicalGesture, out var key, out var modifiers))
        {
            return null;
        }

        foreach (var definition in _definitions)
        {
            if (definition.Id == targetId)
            {
                continue;
            }

            var existing = GetEffectiveGesture(definition.Id, overrides);
            if (TryParseGesture(existing, out var existingKey, out var existingModifiers)
                && existingKey == key
                && existingModifiers == modifiers)
            {
                return definition.Id;
            }
        }

        return null;
    }

    public static IReadOnlyList<DesktopShortcutGroup> BuildGroups(
        IReadOnlyDictionary<string, string>? overrides,
        DesktopShortcutId? recordingId = null)
    {
        return
        [
            new(Localization.Shortcuts.NavigationGroup,
            [
                BuildItem(DesktopShortcutId.NavigateBack, overrides, recordingId),
                BuildItem(DesktopShortcutId.NavigateForward, overrides, recordingId),
                BuildItem(DesktopShortcutId.SearchNavigation, overrides, recordingId),
                BuildItem(DesktopShortcutId.RefreshScope, overrides, recordingId),
            ]),
            new(Localization.Shortcuts.PanelsGroup,
            [
                BuildItem(DesktopShortcutId.ToggleNavigation, overrides, recordingId),
                BuildItem(DesktopShortcutId.ToggleChat, overrides, recordingId),
                BuildItem(DesktopShortcutId.SendChat, overrides, recordingId),
                BuildItem(DesktopShortcutId.OpenSettings, overrides, recordingId),
                BuildItem(DesktopShortcutId.ShowShortcuts, overrides, recordingId),
                BuildItem(DesktopShortcutId.CaptureDiagnosticSnapshot, overrides, recordingId),
            ]),
            new(Localization.Shortcuts.WindowGroup,
            [
                BuildItem(DesktopShortcutId.CloseWindow, overrides, recordingId),
                BuildItem(DesktopShortcutId.ExitApplication, overrides, recordingId),
                BuildItem(DesktopShortcutId.DismissOverlay, overrides, recordingId),
            ]),
        ];
    }

    public static bool IsTextInput(object? source)
    {
        if (source is TextBox or TextPresenter)
        {
            return true;
        }

        return source is Control control && control.FindAncestorOfType<TextBox>() is not null;
    }

    public static bool HandleKeyDown(
        KeyEventArgs args,
        bool isTextInput,
        bool isChatPromptInput,
        IReadOnlyDictionary<string, string>? overrides,
        DesktopShortcutActions actions,
        bool chatFocused = false)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(actions);

        var modifiers = NormalizeModifiers(args.KeyModifiers);
        var key = ResolveKey(args, allowImePhysicalFallback: !isTextInput || modifiers != KeyModifiers.None);
        if (IsBareModifier(key))
        {
            return false;
        }

        foreach (var definition in _definitions)
        {
            if (chatFocused && definition.Id is not (DesktopShortcutId.SendChat or DesktopShortcutId.CloseWindow))
            {
                continue;
            }

            var effective = GetEffectiveGesture(definition.Id, overrides);
            if (!TryParseGesture(effective, out var targetKey, out var targetModifiers)
                || targetKey != key
                || targetModifiers != modifiers)
            {
                continue;
            }

            if (definition.Id == DesktopShortcutId.SendChat && !isChatPromptInput)
            {
                continue;
            }

            if (isTextInput && ShouldPreserveTextEditing(key, modifiers))
            {
                continue;
            }

            if (!Dispatch(definition.Id, actions))
            {
                continue;
            }

            args.Handled = true;
            return true;
        }

        return !chatFocused && HandleSecondaryAliases(args, key, modifiers, isTextInput, overrides, actions);
    }

    private static bool HandleSecondaryAliases(
        KeyEventArgs args,
        Key key,
        KeyModifiers modifiers,
        bool isTextInput,
        IReadOnlyDictionary<string, string>? overrides,
        DesktopShortcutActions actions)
    {
        var primary = PrimaryModifier;

        if (key == Key.BrowserBack && modifiers == KeyModifiers.None
            && !string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.NavigateBack, overrides)))
        {
            actions.NavigateBack();
            args.Handled = true;
            return true;
        }

        if (key == Key.BrowserForward && modifiers == KeyModifiers.None
            && !string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.NavigateForward, overrides)))
        {
            actions.NavigateForward();
            args.Handled = true;
            return true;
        }

        if (key == Key.F1 && modifiers == KeyModifiers.None
            && !string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.ShowShortcuts, overrides)))
        {
            actions.ToggleShortcuts();
            args.Handled = true;
            return true;
        }

        if (!OperatingSystem.IsMacOS() && key == Key.W && modifiers == primary
            && !string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.CloseWindow, overrides)))
        {
            actions.CloseWindow();
            args.Handled = true;
            return true;
        }

        if (isTextInput)
        {
            return false;
        }

        if (key == Key.Z && modifiers == primary
            && !string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.NavigateBack, overrides)))
        {
            actions.NavigateBack();
            args.Handled = true;
            return true;
        }

        var isForwardAlias = (key == Key.Y && modifiers == primary)
            || (key == Key.Z && modifiers == (primary | KeyModifiers.Shift));
        if (!isForwardAlias || string.IsNullOrWhiteSpace(GetEffectiveGesture(DesktopShortcutId.NavigateForward, overrides)))
        {
            return false;
        }

        actions.NavigateForward();
        args.Handled = true;
        return true;
    }

    private static bool Dispatch(DesktopShortcutId id, DesktopShortcutActions actions)
    {
        switch (id)
        {
            case DesktopShortcutId.NavigateBack:
                actions.NavigateBack();
                return true;

            case DesktopShortcutId.NavigateForward:
                actions.NavigateForward();
                return true;

            case DesktopShortcutId.SearchNavigation:
                actions.SearchNavigation();
                return true;

            case DesktopShortcutId.RefreshScope:
                actions.RefreshScope();
                return true;

            case DesktopShortcutId.ToggleNavigation:
                actions.ToggleNavigation();
                return true;

            case DesktopShortcutId.ToggleChat:
                actions.ToggleChat();
                return true;

            case DesktopShortcutId.SendChat:
                actions.SendChat();
                return true;

            case DesktopShortcutId.OpenSettings:
                actions.OpenSettings();
                return true;

            case DesktopShortcutId.ShowShortcuts:
                actions.ToggleShortcuts();
                return true;

            case DesktopShortcutId.CloseWindow:
                actions.CloseWindow();
                return true;

            case DesktopShortcutId.ExitApplication:
                actions.ExitApplication();
                return true;

            case DesktopShortcutId.DismissOverlay:
                return actions.DismissOverlayOrDetail();

            case DesktopShortcutId.CaptureDiagnosticSnapshot:
                if (actions.CaptureDiagnosticSnapshot is null)
                {
                    return false;
                }

                actions.CaptureDiagnosticSnapshot();
                return true;

            default:
                return false;
        }
    }

    private static DesktopShortcutItem BuildItem(
        DesktopShortcutId id,
        IReadOnlyDictionary<string, string>? overrides,
        DesktopShortcutId? recordingId)
    {
        var definition = FindDefinition(id);
        var defaultGesture = definition.DefaultGesture();
        var effectiveGesture = GetEffectiveGesture(id, overrides);
        var isRecording = recordingId == id;
        var isCustomized = overrides?.ContainsKey(definition.Key) == true
            && !string.Equals(effectiveGesture, defaultGesture, StringComparison.Ordinal);
        var isAssigned = !string.IsNullOrWhiteSpace(effectiveGesture);
        var display = isRecording
            ? Localization.Shortcuts.PressKeys
            : FormatForDisplay(effectiveGesture);
        var tokens = isRecording
            ? []
            : BuildKeyTokens(effectiveGesture);
        return new(id, definition.Label(), display, tokens, isAssigned, isCustomized, isRecording);
    }

    private static DesktopShortcutDefinition FindDefinition(DesktopShortcutId id)
    {
        foreach (var definition in _definitions)
        {
            if (definition.Id == id)
            {
                return definition;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(id));
    }

    private static bool ShouldPreserveTextEditing(Key key, KeyModifiers modifiers)
    {
        if (modifiers == KeyModifiers.None || modifiers == KeyModifiers.Shift)
        {
            return key is not (Key.Escape or Key.F1 or Key.F2 or Key.F3 or Key.F4 or Key.F5 or Key.F6
                or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 or Key.F12);
        }

        var primary = PrimaryModifier;
        return (modifiers == primary && key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y)
            || (modifiers == (primary | KeyModifiers.Shift) && key == Key.Z);
    }

    private static Key ResolveKey(KeyEventArgs args, bool allowImePhysicalFallback)
    {
        if (args.Key is not (Key.None or Key.ImeProcessed or Key.DeadCharProcessed or Key.System))
        {
            return args.Key;
        }

        if (!allowImePhysicalFallback && args.Key == Key.ImeProcessed)
        {
            return args.Key;
        }

        return args.PhysicalKey != PhysicalKey.None
            ? args.PhysicalKey.ToQwertyKey()
            : args.Key;
    }

    private static bool IsBareModifier(Key key)
    {
        return key is Key.None
            or Key.LeftCtrl or Key.RightCtrl
            or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin
            or Key.System
            or Key.ImeProcessed
            or Key.DeadCharProcessed;
    }

    private static KeyModifiers NormalizeModifiers(KeyModifiers modifiers)
    {
        return modifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Alt | KeyModifiers.Meta);
    }

    private static string FormatCanonical(Key key, KeyModifiers modifiers)
    {
        var parts = new List<string>(5);
        if ((modifiers & KeyModifiers.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((modifiers & KeyModifiers.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((modifiers & KeyModifiers.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((modifiers & KeyModifiers.Meta) != 0)
        {
            parts.Add("Meta");
        }

        parts.Add(key.ToString());
        return string.Join('+', parts);
    }

    private static List<string> FormatDisplayParts(Key key, KeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if ((modifiers & KeyModifiers.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((modifiers & KeyModifiers.Shift) != 0)
        {
            parts.Add(OperatingSystem.IsMacOS() ? "⇧" : "Shift");
        }

        if ((modifiers & KeyModifiers.Alt) != 0)
        {
            parts.Add(OperatingSystem.IsMacOS() ? "⌥" : "Alt");
        }

        if ((modifiers & KeyModifiers.Meta) != 0)
        {
            parts.Add(OperatingSystem.IsMacOS() ? "⌘" : "Win");
        }

        parts.Add(FormatKeyName(key));
        return parts;
    }

    private static string FormatKeyName(Key key)
    {
        return key switch
        {
            Key.Left => "←",
            Key.Right => "→",
            Key.Up => "↑",
            Key.Down => "↓",
            Key.Escape => "Esc",
            Key.Enter => OperatingSystem.IsMacOS() ? "↵" : "Enter",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemMinus => "-",
            Key.OemPlus => "+",
            Key.Space => "Space",
            Key.Back => "Backspace",
            >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(CultureInfo.InvariantCulture),
            _ => key.ToString(),
        };
    }

    private sealed record DesktopShortcutDefinition(
        DesktopShortcutId Id,
        string Key,
        Func<string> Label,
        Func<string> DefaultGesture,
        bool AllowInsideTextInput);
}