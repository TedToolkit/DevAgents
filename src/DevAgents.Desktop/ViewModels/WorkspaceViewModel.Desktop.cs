// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Desktop.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private bool _applyingDesktopPreference;

    private string? _rawDesktopPreferenceError;

    private Task? _desktopPreferenceSave;

    [ObservableProperty]
    public partial bool CloseToTray { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDesktopPreferenceBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDesktopPreferenceStatus))]
    public partial string? DesktopPreferenceStatus { get; set; }

    public bool HasDesktopPreferenceStatus
    {
        get
        {
            return !string.IsNullOrWhiteSpace(DesktopPreferenceStatus);
        }
    }

    partial void OnCloseToTrayChanged(bool value)
    {
        if (!_applyingDesktopPreference && _desktopPreferences is not null)
        {
            _desktopPreferenceSave = SaveDesktopPreferenceAsync(value);
        }
    }

    internal void RefreshDesktopPreferenceLocalization()
    {
        DesktopPreferenceStatus = LocalizeDesktopPreferenceError(_rawDesktopPreferenceError);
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
            _rawDesktopPreferenceError = state.PreferenceError;
            DesktopPreferenceStatus = LocalizeDesktopPreferenceError(state.PreferenceError);
        }
        finally
        {
            _applyingDesktopPreference = false;
        }
    }

    private async Task SaveDesktopPreferenceAsync(bool closeToTray)
    {
        if (_desktopPreferences is null)
        {
            return;
        }

        IsDesktopPreferenceBusy = true;
        try
        {
            var state = await _desktopPreferences
                .SetPreferenceAsync(new DesktopPreference(closeToTray), CancellationToken.None)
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