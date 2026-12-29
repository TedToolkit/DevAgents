// -----------------------------------------------------------------------
// <copyright file="DesktopShortcutsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Application.Appearance;
using DevAgents.Application.Desktop;
using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.ViewModels;
using DevAgents.Desktop.Views;
using DevAgents.Infrastructure.Appearance;
using DevAgents.Infrastructure.Desktop;

namespace DevAgents.Tests;

internal sealed class DesktopShortcutsTests
{
    [Test]
    public async Task PageHistoryUndoRedoWorksOutsideTextInputsAndPreservesTextUndoInsideTextInputsAsync()
    {
        var backCalls = 0;
        var forwardCalls = 0;
        var actions = CreateActions(
            navigateBack: () => backCalls++,
            navigateForward: () => forwardCalls++);

        var undoOutside = new KeyEventArgs()
        {
            Key = Key.Z,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(undoOutside, isTextInput: false, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(undoOutside.Handled).IsTrue();
        await Assert.That(backCalls).IsEqualTo(1);

        var redoOutside = new KeyEventArgs()
        {
            Key = Key.Y,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(redoOutside, isTextInput: false, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(redoOutside.Handled).IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(1);

        var shiftRedoOutside = new KeyEventArgs()
        {
            Key = Key.Z,
            KeyModifiers = DesktopShortcuts.PrimaryModifier | KeyModifiers.Shift,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(shiftRedoOutside, isTextInput: false, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(2);

        var undoInsideText = new KeyEventArgs()
        {
            Key = Key.Z,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(undoInsideText, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsFalse();
        await Assert.That(undoInsideText.Handled).IsFalse();
        await Assert.That(backCalls).IsEqualTo(1);

        var navBack = OperatingSystem.IsMacOS()
            ? new KeyEventArgs()
            {
                Key = Key.OemOpenBrackets,
                KeyModifiers = KeyModifiers.Meta,
            }
            : new KeyEventArgs()
            {
                Key = Key.Left,
                KeyModifiers = KeyModifiers.Alt,
            };
        await Assert.That(DesktopShortcuts.HandleKeyDown(navBack, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(backCalls).IsEqualTo(2);

        var navForward = OperatingSystem.IsMacOS()
            ? new KeyEventArgs()
            {
                Key = Key.OemCloseBrackets,
                KeyModifiers = KeyModifiers.Meta,
            }
            : new KeyEventArgs()
            {
                Key = Key.Right,
                KeyModifiers = KeyModifiers.Alt,
            };
        await Assert.That(DesktopShortcuts.HandleKeyDown(navForward, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(3);
    }

    [Test]
    public async Task CustomOverridesAndUnassignedShortcutsControlDispatchAndConflictsAsync()
    {
        var toggledNav = 0;
        var exited = 0;
        var actions = CreateActions(
            toggleNavigation: () => toggledNav++,
            exitApplication: () => exited++);

        var overrides = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [DesktopShortcuts.GetKey(DesktopShortcutId.ToggleNavigation)] = "Ctrl+Shift+B",
            [DesktopShortcuts.GetKey(DesktopShortcutId.ExitApplication)] = "",
        };

        await Assert.That(Dispatch(Key.B, DesktopShortcuts.PrimaryModifier, true, false, overrides, actions)).IsFalse();
        await Assert.That(Dispatch(Key.B, KeyModifiers.Control | KeyModifiers.Shift, true, false, overrides, actions)).IsTrue();
        await Assert.That(Dispatch(Key.Q, DesktopShortcuts.PrimaryModifier, false, false, overrides, actions)).IsFalse();
        await Assert.That(toggledNav).IsEqualTo(1);
        await Assert.That(exited).IsEqualTo(0);

        var conflict = DesktopShortcuts.FindConflict(DesktopShortcutId.ToggleChat, "Ctrl+Shift+B", overrides);
        await Assert.That(conflict).IsEqualTo(DesktopShortcutId.ToggleNavigation);
        await Assert.That(DesktopShortcuts.FindConflict(DesktopShortcutId.ToggleNavigation, "Ctrl+Shift+B", overrides)).IsNull();
    }

    [Test]
    public async Task ImeProcessedKeysResolveViaPhysicalKeyWithoutBreakingTextCompositionAsync()
    {
        var settingsCalls = 0;
        var dismissCalls = 0;
        var actions = CreateActions(
            openSettings: () => settingsCalls++,
            dismissOverlayOrDetail: () =>
            {
                dismissCalls++;
                return true;
            });

        var imeOpenSettings = new KeyEventArgs()
        {
            Key = Key.ImeProcessed,
            PhysicalKey = PhysicalKey.Comma,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.TryCapture(imeOpenSettings, out var captured)).IsTrue();
        await Assert.That(captured).IsEqualTo(OperatingSystem.IsMacOS() ? "Meta+OemComma" : "Ctrl+OemComma");
        await Assert.That(DesktopShortcuts.HandleKeyDown(imeOpenSettings, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(settingsCalls).IsEqualTo(1);

        var imeEscapeInText = new KeyEventArgs()
        {
            Key = Key.ImeProcessed,
            PhysicalKey = PhysicalKey.Escape,
            KeyModifiers = KeyModifiers.None,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(imeEscapeInText, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsFalse();
        await Assert.That(dismissCalls).IsEqualTo(0);

        var imeEscapeOutsideText = new KeyEventArgs()
        {
            Key = Key.ImeProcessed,
            PhysicalKey = PhysicalKey.Escape,
            KeyModifiers = KeyModifiers.None,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(imeEscapeOutsideText, isTextInput: false, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(dismissCalls).IsEqualTo(1);

        var unresolvedIme = new KeyEventArgs()
        {
            Key = Key.ImeProcessed,
            PhysicalKey = PhysicalKey.None,
            KeyModifiers = KeyModifiers.Control,
        };
        await Assert.That(DesktopShortcuts.TryCapture(unresolvedIme, out _)).IsFalse();
        await Assert.That(DesktopShortcuts.HandleKeyDown(unresolvedIme, isTextInput: false, isChatPromptInput: false, null, actions))
            .IsFalse();
    }

    [Test]
    public async Task BuildKeyTokensSplitsMultiKeyGesturesWithSeparatorsAsync()
    {
        var altLeft = DesktopShortcuts.BuildKeyTokens("Alt+Left");
        await Assert.That(altLeft.Count).IsEqualTo(2);
        await Assert.That(altLeft[0]).IsEqualTo(new DesktopShortcutKeyToken(OperatingSystem.IsMacOS() ? "⌥" : "Alt", false));
        await Assert.That(altLeft[1]).IsEqualTo(new DesktopShortcutKeyToken("←", true));

        var single = DesktopShortcuts.BuildKeyTokens("F5");
        await Assert.That(single.Count).IsEqualTo(1);
        await Assert.That(single[0]).IsEqualTo(new DesktopShortcutKeyToken("F5", false));

        await Assert.That(DesktopShortcuts.BuildKeyTokens("").Count).IsEqualTo(0);
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task RuntimeSettingsShortcutsTabEditsPersistsAndResetsShortcutsAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-shortcuts-{Guid.NewGuid():N}");
        var desktopPath = Path.Combine(root, "desktop.json");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var desktopPref = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();
                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    workspace.Service,
                    appearance,
                    desktopPreferences: desktopPref);

                var settings = new RuntimeSettingsView() { DataContext = model, };
                var window = new Window() { Content = settings, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    settings.SelectShortcuts();
                    Dispatcher.UIThread.RunJobs();

                    var texts = settings.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(text => text.Text)
                        .Where(text => !string.IsNullOrWhiteSpace(text))
                        .ToArray();
                    await Assert.That(texts).Contains(Localization.Shortcuts.NavigationGroup);
                    await Assert.That(texts).Contains(Localization.Shortcuts.CloseWindow);
                    if (!OperatingSystem.IsMacOS())
                    {
                        await Assert.That(texts).Contains("Alt");
                        await Assert.That(texts).Contains("+");
                        await Assert.That(texts).Contains("←");
                    }

                    model.BeginShortcutRecordingCommand.Execute(DesktopShortcutId.ToggleNavigation);
                    await Assert.That(model.IsRecordingShortcut).IsTrue();

                    await model.ApplyRecordedShortcutAsync(
                        DesktopShortcuts.GetDefaultGesture(DesktopShortcutId.ToggleChat)).ConfigureAwait(true);
                    await Assert.That(model.HasShortcutFeedback).IsTrue();
                    await Assert.That(model.HasCustomShortcuts).IsFalse();

                    await model.ApplyRecordedShortcutAsync("Ctrl+Shift+B").ConfigureAwait(true);
                    await Assert.That(model.HasShortcutFeedback).IsFalse();
                    await Assert.That(model.IsRecordingShortcut).IsFalse();
                    await Assert.That(model.HasCustomShortcuts).IsTrue();

                    var tipFound = Avalonia.Application.Current!.TryFindResource("Loc.Menu.ToggleProjectNavigationTip", out var tip);
                    await Assert.That(tipFound).IsTrue();
                    await Assert.That(tip?.ToString()).Contains(DesktopShortcuts.FormatForDisplay("Ctrl+Shift+B"));

                    await model.ResetAllShortcutsCommand.ExecuteAsync(null).ConfigureAwait(true);
                    await Assert.That(model.HasCustomShortcuts).IsFalse();

                    model.BeginShortcutRecordingCommand.Execute(DesktopShortcutId.SearchNavigation);
                    await model.ClearRecordingShortcutAsync().ConfigureAwait(true);
                    await Assert.That(model.HasSearchShortcutHint).IsFalse();
                    await Assert.That(model.HasCustomShortcuts).IsTrue();

                    await model.StopAsync().ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                using var reopened = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                await Assert.That(reopened.State.Preference.ShortcutOverrides).IsNotNull();
                await Assert.That(reopened.State.Preference.ShortcutOverrides!["searchNavigation"]).IsEqualTo("");
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Test]
    [NotInParallel("DesktopHeadless")]
    public async Task ClickingShortcutButtonInMainWindowSettingsRecordsCancelsAndClearsViaWindowKeyDownAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"devagents-shortcuts-ui-{Guid.NewGuid():N}");
        var desktopPath = Path.Combine(root, "desktop.json");
        var appearancePath = Path.Combine(root, "appearance.json");
        try
        {
            await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
            {
                using var desktopPref = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                using var appearance = new AppearanceService(
                    new AppearancePreferenceStore(new AppearancePreferenceStoreOptions(appearancePath)),
                    new AppearanceFixture());
                using var runtime = new RuntimeFixture().CreateService();
                using var workspace = new WorkspaceFixture();
                var model = new WorkspaceViewModel(
                    new DesktopChatFixture(),
                    runtime,
                    workspace.Service,
                    appearance,
                    desktopPreferences: desktopPref);

                var window = new MainWindow() { DataContext = model, };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                try
                {
                    window.ToggleShortcutsOverlay();
                    Dispatcher.UIThread.RunJobs();

                    var settings = window.GetVisualDescendants().OfType<RuntimeSettingsView>().FirstOrDefault();
                    await Assert.That(settings).IsNotNull();

                    var recordButton = FindShortcutButton(
                        settings!, "shortcutRecordButton", DesktopShortcutId.ToggleNavigation);
                    await Assert.That(recordButton).IsNotNull();

                    recordButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsRecordingShortcut).IsTrue();

                    var recordingItem = FindShortcutItem(settings!, DesktopShortcutId.ToggleNavigation);
                    await Assert.That(recordingItem).IsNotNull();
                    await Assert.That(recordingItem!.DisplayGesture).IsEqualTo(Localization.Shortcuts.PressKeys);

                    var recordArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.B,
                        KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift,
                        Source = window,
                    };
                    window.RaiseEvent(recordArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(recordArgs.Handled).IsTrue();
                    await Assert.That(model.IsRecordingShortcut).IsFalse();
                    await Assert.That(model.HasCustomShortcuts).IsTrue();

                    var initialNav = model.ShowNavigation;
                    var oldGestureArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.B,
                        KeyModifiers = DesktopShortcuts.PrimaryModifier,
                        Source = window,
                    };
                    window.RaiseEvent(oldGestureArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.ShowNavigation).IsEqualTo(initialNav);

                    var newGestureArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.B,
                        KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift,
                        Source = window,
                    };
                    window.RaiseEvent(newGestureArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(newGestureArgs.Handled).IsTrue();
                    await Assert.That(model.ShowNavigation).IsNotEqualTo(initialNav);

                    var recordButton2 = FindShortcutButton(
                        settings!, "shortcutRecordButton", DesktopShortcutId.ToggleNavigation);
                    await Assert.That(recordButton2).IsNotNull();
                    recordButton2!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsRecordingShortcut).IsTrue();

                    var escapeArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Escape,
                        KeyModifiers = KeyModifiers.None,
                        Source = window,
                    };
                    window.RaiseEvent(escapeArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(escapeArgs.Handled).IsTrue();
                    await Assert.That(model.IsRecordingShortcut).IsFalse();
                    await Assert.That(window.GetVisualDescendants().OfType<RuntimeSettingsView>().Any()).IsTrue();

                    var resetButton = FindShortcutButton(
                        settings!, "shortcutResetButton", DesktopShortcutId.ToggleNavigation);
                    await Assert.That(resetButton).IsNotNull();
                    resetButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.HasCustomShortcuts).IsFalse();

                    var recordButton3 = FindShortcutButton(
                        settings!, "shortcutRecordButton", DesktopShortcutId.ToggleNavigation);
                    await Assert.That(recordButton3).IsNotNull();
                    recordButton3!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsRecordingShortcut).IsTrue();

                    var backspaceArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.Back,
                        KeyModifiers = KeyModifiers.None,
                        Source = window,
                    };
                    window.RaiseEvent(backspaceArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(backspaceArgs.Handled).IsTrue();
                    await Assert.That(model.IsRecordingShortcut).IsFalse();
                    await Assert.That(model.HasCustomShortcuts).IsTrue();

                    var recordButton4 = FindShortcutButton(
                        settings!, "shortcutRecordButton", DesktopShortcutId.ToggleChat);
                    await Assert.That(recordButton4).IsNotNull();
                    recordButton4!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsRecordingShortcut).IsTrue();

                    window.ToggleShortcutsOverlay();
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(model.IsRecordingShortcut).IsFalse();

                    var openSettingsArgs = new KeyEventArgs()
                    {
                        RoutedEvent = InputElement.KeyDownEvent,
                        Key = Key.ImeProcessed,
                        PhysicalKey = PhysicalKey.Comma,
                        KeyModifiers = DesktopShortcuts.PrimaryModifier,
                        Source = window,
                    };
                    window.RaiseEvent(openSettingsArgs);
                    Dispatcher.UIThread.RunJobs();
                    await Assert.That(openSettingsArgs.Handled).IsTrue();
                    var reopenedSettings = window.GetVisualDescendants().OfType<RuntimeSettingsView>().FirstOrDefault();
                    await Assert.That(reopenedSettings).IsNotNull();
                    await Assert.That(ReferenceEquals(reopenedSettings, settings)).IsFalse();
                    var origin = reopenedSettings!.FindControl<Button>("AppearanceNavButton")!;
                    origin.Focus();
                    var first = window.ShowConfirmationAsync(new("Confirm", "First", "OK", "Cancel", false));
                    var next = window.ShowConfirmationAsync(new("Confirm", "Next", "OK", "Cancel", false));
                    await Assert.That(await first.ConfigureAwait(true)).IsFalse();
                    Dispatcher.UIThread.RunJobs();
                    var confirmation = window.GetVisualDescendants().OfType<ConfirmationDialog>().Single();
                    var cancel = confirmation.FindControl<Button>("CancelConfirmationButton")!;
                    cancel.Focus();
                    cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Assert.That(await next.ConfigureAwait(true)).IsFalse();
                    await Assert.That(window.ActiveOverlay).IsSameReferenceAs(reopenedSettings);
                    await Assert.That(origin.IsFocused).IsTrue();
                }
                finally
                {
                    await DesktopHeadlessAppBuilder.CloseMainWindowAsync(window).ConfigureAwait(true);
                }

                using var reopened = new DesktopPreferenceService(
                    new DesktopPreferenceStore(new DesktopPreferenceStoreOptions(desktopPath)));
                await Assert.That(reopened.State.Preference.ShortcutOverrides).IsNotNull();
                await Assert.That(reopened.State.Preference.ShortcutOverrides!["toggleNavigation"]).IsEqualTo("");
                return true;
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static Button? FindShortcutButton(RuntimeSettingsView settings, string className, DesktopShortcutId id)
    {
        return settings.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Classes.Contains(className)
                && button.DataContext is DesktopShortcutItem item
                && item.Id == id);
    }

    private static DesktopShortcutItem? FindShortcutItem(RuntimeSettingsView settings, DesktopShortcutId id)
    {
        return settings.GetVisualDescendants()
            .OfType<Button>()
            .Where(button => button.Classes.Contains("shortcutRecordButton"))
            .Select(button => button.DataContext)
            .OfType<DesktopShortcutItem>()
            .FirstOrDefault(item => item.Id == id);
    }

    private static bool Dispatch(
        Key key,
        KeyModifiers modifiers,
        bool isTextInput,
        bool isChatPromptInput,
        IReadOnlyDictionary<string, string>? overrides,
        DesktopShortcutActions actions)
    {
        var args = new KeyEventArgs()
        {
            Key = key,
            KeyModifiers = modifiers,
        };
        return DesktopShortcuts.HandleKeyDown(args, isTextInput, isChatPromptInput, overrides, actions);
    }

    private static DesktopShortcutActions CreateActions(
        Action? navigateBack = null,
        Action? navigateForward = null,
        Action? searchNavigation = null,
        Action? refreshScope = null,
        Action? toggleNavigation = null,
        Action? toggleChat = null,
        Action? sendChat = null,
        Action? openSettings = null,
        Action? toggleShortcuts = null,
        Action? closeWindow = null,
        Action? exitApplication = null,
        Func<bool>? dismissOverlayOrDetail = null)
    {
        return new(
            navigateBack ?? (() => { }),
            navigateForward ?? (() => { }),
            searchNavigation ?? (() => { }),
            refreshScope ?? (() => { }),
            toggleNavigation ?? (() => { }),
            toggleChat ?? (() => { }),
            sendChat ?? (() => { }),
            openSettings ?? (() => { }),
            toggleShortcuts ?? (() => { }),
            closeWindow ?? (() => { }),
            exitApplication ?? (() => { }),
            dismissOverlayOrDetail ?? (() => false));
    }
}