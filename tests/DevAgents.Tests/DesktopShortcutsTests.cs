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

using DevAgents.Application.Appearance;
using DevAgents.Application.Desktop;
using DevAgents.Application.EngineeringTools;
using DevAgents.Application.Repositories;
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

        var altLeft = new KeyEventArgs()
        {
            Key = Key.Left,
            KeyModifiers = KeyModifiers.Alt,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(altLeft, isTextInput: true, isChatPromptInput: false, null, actions))
            .IsTrue();
        await Assert.That(backCalls).IsEqualTo(2);

        var altRight = new KeyEventArgs()
        {
            Key = Key.Right,
            KeyModifiers = KeyModifiers.Alt,
        };
        await Assert.That(DesktopShortcuts.HandleKeyDown(altRight, isTextInput: true, isChatPromptInput: false, null, actions))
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
    [NotInParallel]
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
                    new RepositoryCatalog([]),
                    new DesktopChatFixture(),
                    runtime,
                    new EngineeringToolsService(new StubPassenger()),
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
                    await Assert.That(tip?.ToString()).Contains("Ctrl+Shift+B");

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

    private sealed class StubPassenger : IEngineeringToolLocator
    {
        public string FindPassenger()
        {
            return "Passenger";
        }
    }
}