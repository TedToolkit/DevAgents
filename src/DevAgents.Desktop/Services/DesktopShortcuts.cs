// -----------------------------------------------------------------------
// <copyright file="DesktopShortcuts.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.VisualTree;

using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.Services;

internal static class DesktopShortcuts
{
    public static KeyModifiers PrimaryModifier
    {
        get
        {
            return OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        }
    }

    public static string PrimaryKeyLabel
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘" : "Ctrl";
        }
    }

    public static string NavigateBackDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘[" : "Alt+←";
        }
    }

    public static string NavigateForwardDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘]" : "Alt+→";
        }
    }

    public static string ToggleNavigationDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘B" : "Ctrl+B";
        }
    }

    public static string ToggleChatDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘J" : "Ctrl+J";
        }
    }

    public static string OpenSettingsDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘," : "Ctrl+,";
        }
    }

    public static string SendChatDisplay
    {
        get
        {
            return OperatingSystem.IsMacOS() ? "⌘↵" : "Ctrl+Enter";
        }
    }

    public static KeyGesture ShowShortcutsGesture
    {
        get
        {
            return new(Key.OemQuestion, PrimaryModifier);
        }
    }

    public static KeyGesture ExitApplicationGesture
    {
        get
        {
            return new(Key.Q, PrimaryModifier);
        }
    }

    public static string FormatTooltip(string label, string shortcut)
    {
        return $"{label} ({shortcut})";
    }

    public static IReadOnlyList<DesktopShortcutGroup> BuildGroups()
    {
        var primary = PrimaryKeyLabel;
        var closeWindowKeys = OperatingSystem.IsMacOS()
            ? (IReadOnlyList<string>)["⌘W",]
            : ["Alt+F4", "Ctrl+W",];
        var backKeys = OperatingSystem.IsMacOS()
            ? (IReadOnlyList<string>)["⌘[", "⌘Z",]
            : ["Alt+←", "Ctrl+Z",];
        var forwardKeys = OperatingSystem.IsMacOS()
            ? (IReadOnlyList<string>)["⌘]", "⇧⌘Z",]
            : ["Alt+→", "Ctrl+Y",];

        return
        [
            new(Localization.Shortcuts.NavigationGroup,
            [
                new(Localization.Shortcuts.NavigateBack, backKeys),
                new(Localization.Shortcuts.NavigateForward, forwardKeys),
                new(Localization.Shortcuts.SearchNavigation, [$"{primary}+K",]),
                new(Localization.Shortcuts.RefreshScope, ["F5", $"{primary}+R",]),
            ]),
            new(Localization.Shortcuts.PanelsGroup,
            [
                new(Localization.Shortcuts.ToggleNavigation, [$"{primary}+B",]),
                new(Localization.Shortcuts.ToggleChat, [$"{primary}+J",]),
                new(Localization.Shortcuts.SendChat, [SendChatDisplay,]),
                new(Localization.Shortcuts.OpenSettings, [$"{primary}+,",]),
                new(Localization.Shortcuts.ShowShortcuts, [$"{primary}+/", "F1",]),
            ]),
            new(Localization.Shortcuts.WindowGroup,
            [
                new(Localization.Shortcuts.CloseWindow, closeWindowKeys),
                new(Localization.Shortcuts.ExitApplication, [$"{primary}+Q",]),
                new(Localization.Shortcuts.DismissOverlay, ["Esc",]),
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
        DesktopShortcutActions actions)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(actions);

        var primary = PrimaryModifier;
        var modifiers = args.KeyModifiers;
        var hasPrimary = (modifiers & primary) == primary;
        var hasAlt = (modifiers & KeyModifiers.Alt) == KeyModifiers.Alt;
        var hasShift = (modifiers & KeyModifiers.Shift) == KeyModifiers.Shift;
        var hasExtraOnPrimary = (modifiers & ~primary) != KeyModifiers.None;

        if (args.Key == Key.F4 && modifiers == KeyModifiers.Alt)
        {
            actions.CloseWindow();
            args.Handled = true;
            return true;
        }

        if (args.Key == Key.F5 && modifiers == KeyModifiers.None)
        {
            actions.RefreshScope();
            args.Handled = true;
            return true;
        }

        if (args.Key == Key.F1 && modifiers == KeyModifiers.None)
        {
            actions.ToggleShortcuts();
            args.Handled = true;
            return true;
        }

        if (args.Key == Key.Escape && modifiers == KeyModifiers.None)
        {
            if (actions.DismissOverlayOrDetail())
            {
                args.Handled = true;
                return true;
            }

            return false;
        }

        if (args.Key == Key.BrowserBack && modifiers == KeyModifiers.None)
        {
            actions.NavigateBack();
            args.Handled = true;
            return true;
        }

        if (args.Key == Key.BrowserForward && modifiers == KeyModifiers.None)
        {
            actions.NavigateForward();
            args.Handled = true;
            return true;
        }

        if (hasAlt && !hasPrimary && !hasShift)
        {
            if (args.Key == Key.Left)
            {
                actions.NavigateBack();
                args.Handled = true;
                return true;
            }

            if (args.Key == Key.Right)
            {
                actions.NavigateForward();
                args.Handled = true;
                return true;
            }
        }

        if (hasPrimary && !hasExtraOnPrimary)
        {
            switch (args.Key)
            {
                case Key.B:
                    actions.ToggleNavigation();
                    args.Handled = true;
                    return true;

                case Key.J:
                    actions.ToggleChat();
                    args.Handled = true;
                    return true;

                case Key.K:
                    actions.SearchNavigation();
                    args.Handled = true;
                    return true;

                case Key.R:
                    actions.RefreshScope();
                    args.Handled = true;
                    return true;

                case Key.OemComma:
                    actions.OpenSettings();
                    args.Handled = true;
                    return true;

                case Key.OemQuestion:
                    actions.ToggleShortcuts();
                    args.Handled = true;
                    return true;

                case Key.W:
                    actions.CloseWindow();
                    args.Handled = true;
                    return true;

                case Key.Q:
                    actions.ExitApplication();
                    args.Handled = true;
                    return true;

                case Key.OemOpenBrackets when OperatingSystem.IsMacOS():
                    actions.NavigateBack();
                    args.Handled = true;
                    return true;

                case Key.OemCloseBrackets when OperatingSystem.IsMacOS():
                    actions.NavigateForward();
                    args.Handled = true;
                    return true;

                case Key.Enter when isChatPromptInput:
                    actions.SendChat();
                    args.Handled = true;
                    return true;

                case Key.Z when !isTextInput:
                    actions.NavigateBack();
                    args.Handled = true;
                    return true;

                case Key.Y when !isTextInput:
                    actions.NavigateForward();
                    args.Handled = true;
                    return true;
            }
        }

        if (!hasPrimary || !hasShift || hasAlt || args.Key != Key.Z || isTextInput)
        {
            return false;
        }

        actions.NavigateForward();
        args.Handled = true;
        return true;
    }
}