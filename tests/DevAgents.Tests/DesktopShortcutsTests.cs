// -----------------------------------------------------------------------
// <copyright file="DesktopShortcutsTests.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using DevAgents.Desktop;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;
using DevAgents.Desktop.Views;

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
        await Assert.That(DesktopShortcuts.HandleKeyDown(undoOutside, isTextInput: false, isChatPromptInput: false, actions))
            .IsTrue();
        await Assert.That(undoOutside.Handled).IsTrue();
        await Assert.That(backCalls).IsEqualTo(1);

        var redoOutside = new KeyEventArgs()
        {
            Key = Key.Y,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(redoOutside, isTextInput: false, isChatPromptInput: false, actions))
            .IsTrue();
        await Assert.That(redoOutside.Handled).IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(1);

        var shiftRedoOutside = new KeyEventArgs()
        {
            Key = Key.Z,
            KeyModifiers = DesktopShortcuts.PrimaryModifier | KeyModifiers.Shift,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(shiftRedoOutside, isTextInput: false, isChatPromptInput: false, actions))
            .IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(2);

        var undoInsideText = new KeyEventArgs()
        {
            Key = Key.Z,
            KeyModifiers = DesktopShortcuts.PrimaryModifier,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(undoInsideText, isTextInput: true, isChatPromptInput: false, actions))
            .IsFalse();
        await Assert.That(undoInsideText.Handled).IsFalse();
        await Assert.That(backCalls).IsEqualTo(1);

        var altLeft = new KeyEventArgs()
        {
            Key = Key.Left,
            KeyModifiers = KeyModifiers.Alt,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(altLeft, isTextInput: true, isChatPromptInput: false, actions))
            .IsTrue();
        await Assert.That(backCalls).IsEqualTo(2);

        var altRight = new KeyEventArgs()
        {
            Key = Key.Right,
            KeyModifiers = KeyModifiers.Alt,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(altRight, isTextInput: true, isChatPromptInput: false, actions))
            .IsTrue();
        await Assert.That(forwardCalls).IsEqualTo(3);
    }

    [Test]
    public async Task WindowPanelAndActionShortcutsDispatchExpectedCallbacksAsync()
    {
        var toggledNav = 0;
        var toggledChat = 0;
        var searched = 0;
        var refreshed = 0;
        var sentChat = 0;
        var openedSettings = 0;
        var toggledShortcuts = 0;
        var closedWindow = 0;
        var exitedApp = 0;
        var dismissed = 0;

        var actions = CreateActions(
            searchNavigation: () => searched++,
            refreshScope: () => refreshed++,
            toggleNavigation: () => toggledNav++,
            toggleChat: () => toggledChat++,
            sendChat: () => sentChat++,
            openSettings: () => openedSettings++,
            toggleShortcuts: () => toggledShortcuts++,
            closeWindow: () => closedWindow++,
            exitApplication: () => exitedApp++,
            dismissOverlayOrDetail: () =>
            {
                dismissed++;
                return true;
            });

        var primary = DesktopShortcuts.PrimaryModifier;

        await Assert.That(Dispatch(Key.B, primary, true, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.J, primary, true, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.K, primary, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.F5, KeyModifiers.None, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.OemComma, primary, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.OemQuestion, primary, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.F4, KeyModifiers.Alt, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.W, primary, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.Q, primary, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.Escape, KeyModifiers.None, false, false, actions)).IsTrue();
        await Assert.That(Dispatch(Key.Enter, primary, true, true, actions)).IsTrue();
        await Assert.That(Dispatch(Key.Enter, primary, true, false, actions)).IsFalse();

        await Assert.That(toggledNav).IsEqualTo(1);
        await Assert.That(toggledChat).IsEqualTo(1);
        await Assert.That(searched).IsEqualTo(1);
        await Assert.That(refreshed).IsEqualTo(1);
        await Assert.That(openedSettings).IsEqualTo(1);
        await Assert.That(toggledShortcuts).IsEqualTo(1);
        await Assert.That(closedWindow).IsEqualTo(2);
        await Assert.That(exitedApp).IsEqualTo(1);
        await Assert.That(dismissed).IsEqualTo(1);
        await Assert.That(sentChat).IsEqualTo(1);
    }

    [Test]
    [NotInParallel]
    public async Task KeyboardShortcutsViewRendersLocalizedGroupsAsync()
    {
        await DesktopHeadlessAppBuilder.DispatchAsync<bool>(async () =>
        {
            var view = new KeyboardShortcutsView();
            var window = new Window() { Content = view, };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var texts = view.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Select(text => text.Text)
                    .Where(text => !string.IsNullOrWhiteSpace(text))
                    .ToArray();
                await Assert.That(texts).Contains(Localization.Shortcuts.Title);
                await Assert.That(texts).Contains(Localization.Shortcuts.NavigationGroup);
                await Assert.That(texts).Contains(Localization.Shortcuts.CloseWindow);
            }
            finally
            {
                window.Close();
            }

            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private static bool Dispatch(
        Key key,
        KeyModifiers modifiers,
        bool isTextInput,
        bool isChatPromptInput,
        DesktopShortcutActions actions)
    {
        var args = new KeyEventArgs()
        {
            Key = key,
            KeyModifiers = modifiers,
        };
        return DesktopShortcuts.HandleKeyDown(args, isTextInput, isChatPromptInput, actions);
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