// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Updates.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

using Material.Icons;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private bool _applyingUpdateState;

    private Task? _updatePreferenceSave;

    public event EventHandler? RestartToUpdateRequested;

    public event EventHandler<Uri>? ExternalUpdateUriRequested;

    [ObservableProperty]
    public partial bool ShowUpdateIndicator { get; set; }

    [ObservableProperty]
    public partial string UpdateIndicatorText { get; set; } = "";

    [ObservableProperty]
    public partial string UpdateIndicatorTooltip { get; set; } = "";

    [ObservableProperty]
    public partial MaterialIconKind UpdateIndicatorIcon { get; set; } = MaterialIconKind.ArrowDownCircleOutline;

    [ObservableProperty]
    public partial bool IsUpdateIndicatorWarning { get; set; }

    [ObservableProperty]
    public partial bool IsUpdateIndicatorBusy { get; set; }

    [ObservableProperty]
    public partial string CurrentApplicationVersion { get; set; } = "";

    [ObservableProperty]
    public partial string UpdateInstallSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool HasAvailableUpdate { get; set; }

    [ObservableProperty]
    public partial string AvailableUpdateVersion { get; set; } = "";

    [ObservableProperty]
    public partial Uri? UpdateReleasesPageUri { get; set; }

    [ObservableProperty]
    public partial string AvailableUpdateReleaseNotes { get; set; } = "";

    [ObservableProperty]
    public partial bool HasAvailableUpdateReleaseNotes { get; set; }

    [ObservableProperty]
    public partial string UpdateStatusText { get; set; } = "";

    [ObservableProperty]
    public partial string UpdateFailureText { get; set; } = "";

    [ObservableProperty]
    public partial bool HasUpdateFailure { get; set; }

    [ObservableProperty]
    public partial bool IsUpdateChecking { get; set; }

    [ObservableProperty]
    public partial bool IsUpdateDownloading { get; set; }

    [ObservableProperty]
    public partial int UpdateDownloadProgressPercent { get; set; }

    [ObservableProperty]
    public partial bool CanDownloadUpdate { get; set; }

    [ObservableProperty]
    public partial bool CanRestartToUpdate { get; set; }

    [ObservableProperty]
    public partial bool CanRetryUpdate { get; set; }

    [ObservableProperty]
    public partial bool CheckForUpdatesAutomatically { get; set; } = true;

    [ObservableProperty]
    public partial IReadOnlyList<LocalizedOption<UpdateChannel>> UpdateChannelOptions { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<UpdateChannel>? SelectedUpdateChannel { get; set; }

    [ObservableProperty]
    public partial bool IsUpdatePreferenceBusy { get; set; }

    public void PrepareForWindowClose()
    {
        _updates?.PrepareForWindowClose();
    }

    internal void RefreshUpdateLocalization()
    {
        if (_updates is not null)
        {
            ApplyUpdateState(_updates.State);
            return;
        }

        RefreshUpdateChannelOptions(new ApplicationUpdatePreference());
    }

    partial void OnCheckForUpdatesAutomaticallyChanged(bool value)
    {
        QueueUpdatePreferenceSave();
    }

    partial void OnSelectedUpdateChannelChanged(LocalizedOption<UpdateChannel>? value)
    {
        if (value is not null)
        {
            QueueUpdatePreferenceSave();
        }
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync(CancellationToken cancellationToken)
    {
        if (_updates is null)
        {
            return;
        }

        await _updates.CheckForUpdatesAsync(true, cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task DownloadUpdateAsync(CancellationToken cancellationToken)
    {
        if (_updates is null)
        {
            return;
        }

        await _updates.DownloadAvailableUpdateAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task RestartToUpdateAsync(CancellationToken cancellationToken)
    {
        if (_updates is null)
        {
            return;
        }

        await _updates.RequestRestartToUpdateAsync(cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ActivateUpdateIndicatorAsync(CancellationToken cancellationToken)
    {
        if (_updates is null)
        {
            return;
        }

        var state = _updates.State;
        switch (state.Stage)
        {
            case ApplicationUpdateStage.Ready:
                await _updates.RequestRestartToUpdateAsync(cancellationToken).ConfigureAwait(true);
                break;

            case ApplicationUpdateStage.Failed:
                if (state.CanSelfUpdate && state.AvailableRelease is not null)
                {
                    await _updates.DownloadAvailableUpdateAsync(cancellationToken).ConfigureAwait(true);
                }
                else
                {
                    await _updates.CheckForUpdatesAsync(true, cancellationToken).ConfigureAwait(true);
                }

                break;

            case ApplicationUpdateStage.Available:
                if (state.CanSelfUpdate)
                {
                    await _updates.DownloadAvailableUpdateAsync(cancellationToken).ConfigureAwait(true);
                }
                else if (state.AvailableRelease is { } release)
                {
                    ExternalUpdateUriRequested?.Invoke(this, release.LinkUri);
                }

                break;
        }
    }

    private void UpdateServiceChanged(object? sender, ApplicationUpdateStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() => ApplyUpdateState(args.State));
    }

    private void UpdateRestartRequested(object? sender, EventArgs args)
    {
        Dispatcher.UIThread.Post(() => RestartToUpdateRequested?.Invoke(this, EventArgs.Empty));
    }

    private void QueueUpdatePreferenceSave()
    {
        if (_applyingUpdateState || _updates is null)
        {
            return;
        }

        var next = new ApplicationUpdatePreference(
            CheckForUpdatesAutomatically,
            SelectedUpdateChannel?.Value ?? _updates.State.Preference.Channel);
        _updatePreferenceSave = SaveUpdatePreferenceAsync(next);
    }

    private async Task SaveUpdatePreferenceAsync(ApplicationUpdatePreference preference)
    {
        if (_updates is null)
        {
            return;
        }

        IsUpdatePreferenceBusy = true;
        try
        {
            await _updates.SetPreferenceAsync(preference, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            IsUpdatePreferenceBusy = false;
        }
    }

    private void ApplyUpdateState(ApplicationUpdateState state)
    {
        _applyingUpdateState = true;
        try
        {
            CurrentApplicationVersion = state.CurrentVersion;
            UpdateInstallSummary = state.ManualUpdateReason
                ?? state.InstallLocation
                ?? "";
            var release = state.AvailableRelease;
            HasAvailableUpdate = release is not null;
            AvailableUpdateVersion = release?.Version ?? "";
            UpdateReleasesPageUri = release?.PageUri ?? state.ReleasesPageUri;
            AvailableUpdateReleaseNotes = release?.ReleaseNotes ?? "";
            HasAvailableUpdateReleaseNotes = !string.IsNullOrWhiteSpace(AvailableUpdateReleaseNotes);
            IsUpdateChecking = state.Stage == ApplicationUpdateStage.Checking;
            IsUpdateDownloading = state.Stage == ApplicationUpdateStage.Downloading;
            UpdateDownloadProgressPercent = state.DownloadProgressPercent;
            UpdateStatusText = FormatUpdateStatusText(state);
            UpdateFailureText = state.FailureMessage ?? "";
            HasUpdateFailure = !string.IsNullOrWhiteSpace(UpdateFailureText);
            CanDownloadUpdate = state.Stage == ApplicationUpdateStage.Available && state.CanSelfUpdate;
            CanRestartToUpdate = state.Stage == ApplicationUpdateStage.Ready;
            CanRetryUpdate = state.Stage == ApplicationUpdateStage.Failed;

            CheckForUpdatesAutomatically = state.Preference.CheckForUpdates;
            RefreshUpdateChannelOptions(state.Preference);

            ApplyIndicatorPresentation(state);
        }
        finally
        {
            _applyingUpdateState = false;
        }
    }

    private void RefreshUpdateChannelOptions(ApplicationUpdatePreference preference)
    {
        var channels = new LocalizedOption<UpdateChannel>[]
        {
            new(UpdateChannel.Stable, Localization.Updates.ChannelStable),
            new(UpdateChannel.Prerelease, Localization.Updates.ChannelPrerelease),
        };
        UpdateChannelOptions = channels;
        SelectedUpdateChannel = channels.FirstOrDefault(item => item.Value == preference.Channel) ?? channels[0];
    }

    private void ApplyIndicatorPresentation(ApplicationUpdateState state)
    {
        ShowUpdateIndicator = state.HasNotice;
        if (!state.HasNotice)
        {
            UpdateIndicatorText = "";
            UpdateIndicatorTooltip = "";
            IsUpdateIndicatorWarning = false;
            IsUpdateIndicatorBusy = false;
            return;
        }

        var version = state.AvailableRelease?.Version ?? state.CurrentVersion;
        var isSecurity = state.AvailableRelease?.SecuritySummary is not null;
        IsUpdateIndicatorBusy = state.Stage == ApplicationUpdateStage.Restarting;
        IsUpdateIndicatorWarning = isSecurity || state.Stage == ApplicationUpdateStage.Failed;

        UpdateIndicatorText = state.Stage switch
        {
            ApplicationUpdateStage.Available => Localization.Updates.IndicatorAvailable(version),
            ApplicationUpdateStage.Downloading => Localization.Updates.IndicatorDownloading(
                version, state.DownloadProgressPercent.ToString(CultureInfo.InvariantCulture)),
            ApplicationUpdateStage.Ready => Localization.Updates.IndicatorReady(version),
            ApplicationUpdateStage.Restarting => Localization.Updates.IndicatorRestarting(version),
            ApplicationUpdateStage.Failed => Localization.Updates.IndicatorFailed(version),
            _ => "",
        };

        UpdateIndicatorIcon = state.Stage switch
        {
            ApplicationUpdateStage.Ready or ApplicationUpdateStage.Restarting => MaterialIconKind.Restart,
            ApplicationUpdateStage.Failed => MaterialIconKind.AlertCircleOutline,
            _ => isSecurity ? MaterialIconKind.ShieldAlertOutline : MaterialIconKind.ArrowDownCircleOutline,
        };

        UpdateIndicatorTooltip = BuildIndicatorTooltip(state);
    }

    private static string FormatUpdateStatusText(ApplicationUpdateState state)
    {
        return state.Stage switch
        {
            ApplicationUpdateStage.Checking => Localization.Updates.Checking,
            ApplicationUpdateStage.UpToDate => state.StatusMessage ?? Localization.Updates.UpToDate,
            ApplicationUpdateStage.Downloading => Localization.Updates.Downloading,
            ApplicationUpdateStage.Restarting => Localization.Updates.Restarting,
            _ => state.StatusMessage ?? "",
        };
    }

    private static string BuildIndicatorTooltip(ApplicationUpdateState state)
    {
        var lines = new List<string>() { $"{Localization.Updates.CurrentVersion}: {state.CurrentVersion}", };
        if (state.AvailableRelease is { } release)
        {
            lines.Add($"{Localization.Updates.AvailableVersion}: {release.Version}");
            if (!string.IsNullOrWhiteSpace(release.SecuritySummary))
            {
                lines.Add(release.SecuritySummary);
            }
        }

        if (!string.IsNullOrWhiteSpace(state.FailureMessage))
        {
            lines.Add(state.FailureMessage);
        }
        else if (!string.IsNullOrWhiteSpace(state.StatusMessage))
        {
            lines.Add(state.StatusMessage);
        }

        var actionHint = state.Stage switch
        {
            ApplicationUpdateStage.Ready => Localization.Updates.RestartToUpdate,
            ApplicationUpdateStage.Failed => Localization.Updates.Retry,
            ApplicationUpdateStage.Available when state.CanSelfUpdate => Localization.Updates.CheckForUpdates,
            _ => Localization.Updates.OpenReleasePage,
        };
        lines.Add(actionHint);
        return string.Join(Environment.NewLine, lines);
    }
}