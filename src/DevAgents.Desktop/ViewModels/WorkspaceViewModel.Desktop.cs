// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Desktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Input;
using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private bool _applyingDesktopPreference;

    private string? _rawDesktopPreferenceError;

    private IReadOnlyDictionary<string, string>? _shortcutOverrides;

    private DesktopShortcutId? _recordingShortcutId;

    private Task? _desktopPreferenceSave;

    [ObservableProperty]
    public partial bool CloseToTray { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDesktopPreferenceBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDesktopPreferenceStatus))]
    public partial string? DesktopPreferenceStatus { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DesktopShortcutGroup> ShortcutGroups { get; set; } = DesktopShortcuts.BuildGroups(null);

    [ObservableProperty]
    public partial bool HasCustomShortcuts { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShortcutFeedback))]
    public partial string? ShortcutFeedback { get; set; }

    [ObservableProperty]
    public partial bool IsRecordingShortcut { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchShortcutHint))]
    public partial string SearchShortcutHint { get; set; } =
        DesktopShortcuts.GetDisplayGesture(DesktopShortcutId.SearchNavigation, null);

    [ObservableProperty]
    public partial KeyGesture? ShowShortcutsMenuGesture { get; set; } =
        DesktopShortcuts.TryToKeyGesture(DesktopShortcutId.ShowShortcuts, null);

    [ObservableProperty]
    public partial KeyGesture? ExitMenuGesture { get; set; } =
        DesktopShortcuts.TryToKeyGesture(DesktopShortcutId.ExitApplication, null);

    public bool HasDesktopPreferenceStatus
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DesktopPreferenceStatus);
        }
    }

    public bool HasShortcutFeedback
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ShortcutFeedback);
        }
    }

    public bool HasSearchShortcutHint
    {
        get
        {
            return !string.IsNullOrWhiteSpace(SearchShortcutHint);
        }
    }

    internal IReadOnlyDictionary<string, string>? ShortcutOverrides
    {
        get
        {
            return _shortcutOverrides;
        }
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        if (!_applyingDesktopPreference && _desktopPreferences is not null)
        {
            _desktopPreferenceSave = SaveDesktopPreferenceAsync(new DesktopPreference(value, _shortcutOverrides));
        }
    }

    internal void RefreshDesktopPreferenceLocalization()
    {
        DesktopPreferenceStatus = LocalizeDesktopPreferenceError(_rawDesktopPreferenceError);
        RefreshShortcutPresentation();
        DesktopLocalizationResources.Apply(Avalonia.Application.Current, _shortcutOverrides);
    }

    [RelayCommand]
    private void BeginShortcutRecording(DesktopShortcutId id)
    {
        ShortcutFeedback = null;
        _recordingShortcutId = _recordingShortcutId == id ? null : id;
        IsRecordingShortcut = _recordingShortcutId is not null;
        RefreshShortcutPresentation();
    }

    internal void CancelShortcutRecording()
    {
        if (_recordingShortcutId is null && ShortcutFeedback is null)
        {
            return;
        }

        _recordingShortcutId = null;
        IsRecordingShortcut = false;
        ShortcutFeedback = null;
        RefreshShortcutPresentation();
    }

    internal async Task ApplyRecordedShortcutAsync(string canonicalGesture)
    {
        if (_recordingShortcutId is not { } targetId)
        {
            return;
        }

        var conflict = DesktopShortcuts.FindConflict(targetId, canonicalGesture, _shortcutOverrides);
        if (conflict is { } conflictId)
        {
            var display = DesktopShortcuts.FormatForDisplay(canonicalGesture);
            var action = DesktopShortcuts.GetLabel(conflictId);
            ShortcutFeedback = Localization.Shortcuts.ConflictMessage(display, action);
            return;
        }

        ShortcutFeedback = null;
        await SaveShortcutOverrideAsync(targetId, canonicalGesture).ConfigureAwait(true);
    }

    internal async Task ClearRecordingShortcutAsync()
    {
        if (_recordingShortcutId is not { } targetId)
        {
            return;
        }

        ShortcutFeedback = null;
        await SaveShortcutOverrideAsync(targetId, "").ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ResetShortcutAsync(DesktopShortcutId id)
    {
        ShortcutFeedback = null;
        await SaveShortcutOverrideAsync(id, null).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ResetAllShortcutsAsync()
    {
        _recordingShortcutId = null;
        IsRecordingShortcut = false;
        ShortcutFeedback = null;
        var next = new DesktopPreference(CloseToTray, null);
        if (_desktopPreferences is null)
        {
            ApplyDesktopPreferenceState(new DesktopPreferenceState(next));
            return;
        }

        await SaveDesktopPreferenceAsync(next).ConfigureAwait(true);
    }

    private async Task SaveShortcutOverrideAsync(DesktopShortcutId id, string? canonicalGesture)
    {
        var key = DesktopShortcuts.GetKey(id);
        var defaultGesture = DesktopShortcuts.GetDefaultGesture(id);
        var nextOverrides = _shortcutOverrides is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(_shortcutOverrides, StringComparer.Ordinal);

        if (canonicalGesture is null || string.Equals(canonicalGesture, defaultGesture, StringComparison.Ordinal))
        {
            nextOverrides.Remove(key);
        }
        else
        {
            nextOverrides[key] = canonicalGesture;
        }

        _recordingShortcutId = null;
        IsRecordingShortcut = false;
        var normalized = nextOverrides.Count > 0 ? nextOverrides : null;
        var next = new DesktopPreference(CloseToTray, normalized);
        if (_desktopPreferences is null)
        {
            ApplyDesktopPreferenceState(new DesktopPreferenceState(next));
            return;
        }

        await SaveDesktopPreferenceAsync(next).ConfigureAwait(true);
    }

    private void DesktopPreferenceChanged(object? sender, DesktopPreferenceChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyDesktopPreferenceState(args.State));
    }

    private void ApplyDesktopPreferenceState(DesktopPreferenceState state)
    {
        _applyingDesktopPreference = true;
        try
        {
            CloseToTray = state.Preference.CloseToTray;
            _shortcutOverrides = state.Preference.ShortcutOverrides;
            _rawDesktopPreferenceError = state.PreferenceError;
            DesktopPreferenceStatus = LocalizeDesktopPreferenceError(state.PreferenceError);
            RefreshShortcutPresentation();
            DesktopLocalizationResources.Apply(Avalonia.Application.Current, _shortcutOverrides);
        }
        finally
        {
            _applyingDesktopPreference = false;
        }
    }

    private void RefreshShortcutPresentation()
    {
        ShortcutGroups = DesktopShortcuts.BuildGroups(_shortcutOverrides, _recordingShortcutId);
        HasCustomShortcuts = _shortcutOverrides is { Count: > 0, };
        var searchGesture = DesktopShortcuts.GetEffectiveGesture(DesktopShortcutId.SearchNavigation, _shortcutOverrides);
        SearchShortcutHint = string.IsNullOrWhiteSpace(searchGesture)
            ? ""
            : DesktopShortcuts.FormatForDisplay(searchGesture);
        ShowShortcutsMenuGesture = DesktopShortcuts.TryToKeyGesture(DesktopShortcutId.ShowShortcuts, _shortcutOverrides);
        ExitMenuGesture = DesktopShortcuts.TryToKeyGesture(DesktopShortcutId.ExitApplication, _shortcutOverrides);
    }

    private async Task SaveDesktopPreferenceAsync(DesktopPreference preference)
    {
        if (_desktopPreferences is null)
        {
            return;
        }

        IsDesktopPreferenceBusy = true;
        try
        {
            var state = await _desktopPreferences
                .SetPreferenceAsync(preference, CancellationToken.None)
                .ConfigureAwait(true);
            ApplyDesktopPreferenceState(state);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            DesktopPreferenceStatus = exception.Message;
        }
        finally
        {
            IsDesktopPreferenceBusy = false;
        }
    }

    private static string? LocalizeDesktopPreferenceError(string? error)
    {
        return error switch
        {
            null => null,
            "Could not read desktop settings. Toggle the setting to recover." => Localization.Tray.ReadError,
            "Could not save desktop settings. Retry the change." => Localization.Tray.SaveError,
            _ => error,
        };
    }
}