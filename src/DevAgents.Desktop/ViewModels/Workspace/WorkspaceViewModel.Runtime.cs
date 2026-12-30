// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Runtime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;
using DevAgents.Desktop.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private readonly HashSet<Guid> _checkingProfiles = [];

    private bool _applyingState;

    private Task? _preferenceSave;

    private DateTimeOffset _lastPopupRefreshTriggeredAt;

    [ObservableProperty]
    public partial bool AllowCreditsOverage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    [NotifyPropertyChangedFor(nameof(CanSaveAcpProfile))]
    public partial bool IsRuntimeBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    public partial bool IsCheckingCodex { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCheckingRuntime))]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
    public partial bool IsCheckingGemini { get; set; } = true;

    public bool IsCheckingRuntime
    {
        get
        {
            return IsCheckingCodex || IsCheckingGemini;
        }
    }

    public bool CanRefreshRuntime
    {
        get
        {
            return !IsRuntimeBusy && !IsCheckingRuntime;
        }
    }

    [ObservableProperty]
    public partial string UsageRefreshIntervalText { get; set; } = RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS
        .ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string MaxConcurrentAgentsText { get; set; } = RuntimePreference.DEFAULT_MAX_CONCURRENT_AGENTS
        .ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string MaxConcurrentTasksText { get; set; } = RuntimePreference.DEFAULT_MAX_CONCURRENT_TASKS
        .ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string MaxConcurrentReviewsText { get; set; } = RuntimePreference.DEFAULT_MAX_CONCURRENT_REVIEWS
        .ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectedRuntimeIndicators))]
    public partial IReadOnlyList<RuntimeStatusItem> RuntimeUsageIndicators { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeStatusGroup> RuntimeUsageIndicatorGroups { get; set; } = [];

    public bool HasConnectedRuntimeIndicators
    {
        get
        {
            return RuntimeUsageIndicators.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUsagePopupSections))]
    public partial IReadOnlyList<RuntimeUsagePopupSection> UsagePopupSections { get; set; } = [];

    public bool HasUsagePopupSections
    {
        get
        {
            return UsagePopupSections.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasConnectedAiItems))]
    public partial IReadOnlyList<ConnectedAiItem> ConnectedAiItems { get; set; } = [];

    public bool HasConnectedAiItems
    {
        get
        {
            return ConnectedAiItems.Count > 0;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectCodex))]
    [NotifyPropertyChangedFor(nameof(IsConnectGemini))]
    [NotifyPropertyChangedFor(nameof(IsConnectClaude))]
    [NotifyPropertyChangedFor(nameof(IsConnectAcp))]
    public partial RuntimeKind ConnectDialogProvider { get; set; } = RuntimeKind.Codex;

    public bool IsConnectCodex
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.Codex;
        }
    }

    public bool IsConnectGemini
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.Gemini;
        }
    }

    public bool IsConnectClaude
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.ClaudeCode;
        }
    }

    public bool IsConnectAcp
    {
        get
        {
            return ConnectDialogProvider == RuntimeKind.Acp;
        }
    }

    [ObservableProperty]
    public partial Guid? EditingAcpProfileId { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveAcpProfile))]
    public partial string AcpDisplayName { get; set; } = "Pi";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveAcpProfile))]
    [NotifyPropertyChangedFor(nameof(IsAcpPiPreset))]
    public partial string AcpExecutable { get; set; } = "pi-acp";

    public bool IsAcpPiPreset
    {
        get
        {
            return string.Equals(AcpExecutable.Trim(), "pi-acp", StringComparison.OrdinalIgnoreCase);
        }
    }

    [ObservableProperty]
    public partial string AcpArguments { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveAcpProfile))]
    public partial bool AcpUserManagedAcknowledged { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAcpFormError))]
    public partial string? AcpFormError { get; set; }

    public bool HasAcpFormError
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AcpFormError);
        }
    }

    public bool CanSaveAcpProfile
    {
        get
        {
            return !IsRuntimeBusy
                && !string.IsNullOrWhiteSpace(AcpDisplayName)
                && !string.IsNullOrWhiteSpace(AcpExecutable)
                && AcpUserManagedAcknowledged;
        }
    }

    [ObservableProperty]
    public partial string AccountStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountDiagnostic))]
    public partial string? AccountDiagnostic { get; set; }

    public bool HasAccountDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AccountDiagnostic);
        }
    }

    [ObservableProperty]
    public partial string GeminiAccountStatus { get; set; } = Localization.Common.NotChecked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeminiAccountDiagnostic))]
    public partial string? GeminiAccountDiagnostic { get; set; }

    public bool HasGeminiAccountDiagnostic
    {
        get
        {
            return !string.IsNullOrWhiteSpace(GeminiAccountDiagnostic);
        }
    }

    [ObservableProperty]
    public partial string SignInStatus { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSignInUri))]
    public partial Uri? SignInUri { get; set; }

    public bool HasSignInUri
    {
        get
        {
            return SignInUri is not null;
        }
    }

    public async Task RemoveAiProfileAsync(Guid profileId)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.RemoveProfileAsync(profileId, CancellationToken.None).ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            AccountDiagnostic = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    public bool TryRefreshUsageOnPopupOpen(DateTimeOffset? now = null)
    {
        var state = _runtime.State;
        RefreshUsagePresentation(state);
        if (!CanRefreshRuntime)
        {
            return false;
        }

        var cooldown = GetPopupRefreshCooldown(state.Preference);
        var current = now ?? DateTimeOffset.UtcNow;
        if (current - _lastPopupRefreshTriggeredAt < cooldown)
        {
            return false;
        }

        var snapshots = state.AllRuntimes;
        var hasConnected = false;
        var allFresh = true;
        foreach (var item in snapshots)
        {
            if (item.Connection != RuntimeConnection.Connected)
            {
                continue;
            }

            hasConnected = true;
            if (item.Usage.ObservedAt is not { } observed || current - observed >= cooldown)
            {
                allFresh = false;
                break;
            }
        }

        if (hasConnected && allFresh)
        {
            return false;
        }

        _lastPopupRefreshTriggeredAt = current;
        CheckConnectionCommand.Execute(null);
        return true;
    }

    internal static bool IsRuntimeCheckFailure(Exception exception)
    {
        return exception is IOException or InvalidOperationException or UnauthorizedAccessException or ArgumentException
            or Win32Exception or JsonException or NotSupportedException or TimeoutException
            or OperationCanceledException or EntryPointNotFoundException or DllNotFoundException;
    }

    partial void OnAllowCreditsOverageChanged(bool value)
    {
        if (!_applyingState)
        {
            _preferenceSave = SaveAllowCreditsOverageAsync(value);
        }
    }

    partial void OnUsageRefreshIntervalTextChanged(string value)
    {
        if (_applyingState)
        {
            return;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 0)
        {
            _applyingState = true;
            try
            {
                UsageRefreshIntervalText = _runtime.State.Preference.EffectiveUsageRefreshIntervalSeconds
                    .ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _applyingState = false;
            }

            return;
        }

        _preferenceSave = SaveUsageRefreshIntervalAsync(parsed);
    }

    partial void OnMaxConcurrentAgentsTextChanged(string value)
    {
        UpdateLimit(value, _runtime.State.Preference.EffectiveMaxConcurrentAgents, RuntimePreference.DEFAULT_MAX_CONCURRENT_AGENTS,
            text => MaxConcurrentAgentsText = text, (current, limit) => current with { MaxConcurrentAgents = limit, });
    }

    partial void OnMaxConcurrentTasksTextChanged(string value)
    {
        UpdateLimit(value, _runtime.State.Preference.EffectiveMaxConcurrentTasks, RuntimePreference.DEFAULT_MAX_CONCURRENT_TASKS,
            text => MaxConcurrentTasksText = text, (current, limit) => current with { MaxConcurrentTasks = limit, });
    }

    partial void OnMaxConcurrentReviewsTextChanged(string value)
    {
        UpdateLimit(value, _runtime.State.Preference.EffectiveMaxConcurrentReviews, RuntimePreference.DEFAULT_MAX_CONCURRENT_REVIEWS,
            text => MaxConcurrentReviewsText = text, (current, limit) => current with { MaxConcurrentReviews = limit, });
    }

    private void UpdateLimit(string text, int current, int fallback, Action<string> restore,
        Func<RuntimePreference, int?, RuntimePreference> update)
    {
        if (_applyingState)
        {
            return;
        }

        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0)
        {
            _preferenceSave = UpdatePreferenceAsync(preference => update(preference, count == fallback ? null : count));
            return;
        }

        _applyingState = true;
        try
        {
            restore(current.ToString(CultureInfo.InvariantCulture));
        }
        finally
        {
            _applyingState = false;
        }
    }

    private void RuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyState(_runtime.State);
            _backgroundScope.Run(_ => RefreshApplicationAgentRolesAsync());
        });
    }

    private void ApplyState(RuntimeSettingsState state)
    {
        _applyingState = true;
        try
        {
            var snapshots = state.AllRuntimes;
            var snapshot = state.Snapshot;
            var codex = snapshots.FirstOrDefault(item => item.Runtime == RuntimeKind.Codex) ?? snapshot;
            AccountStatus = RuntimeUsagePresenter.FormatConnectionLabel(codex);
            AccountDiagnostic = codex.Diagnostic;

            var gemini = snapshots.FirstOrDefault(item => item.Runtime == RuntimeKind.Gemini);
            GeminiAccountStatus = gemini is null
                ? Localization.Common.Unavailable
                : RuntimeUsagePresenter.FormatConnectionLabel(gemini);
            GeminiAccountDiagnostic = gemini?.Diagnostic;

            var codexSnapshots = snapshots.Where(item => item.Runtime == RuntimeKind.Codex).ToArray();
            if (codexSnapshots.Length == 0 || codexSnapshots.All(item => item.Connection != RuntimeConnection.Unknown))
            {
                IsCheckingCodex = false;
            }

            var geminiSnapshots = snapshots.Where(item => item.Runtime == RuntimeKind.Gemini).ToArray();
            if (geminiSnapshots.Length == 0 || geminiSnapshots.All(item => item.Connection != RuntimeConnection.Unknown))
            {
                IsCheckingGemini = false;
            }

            AllowCreditsOverage = state.Preference.AllowCreditsOverage;
            UsageRefreshIntervalText = state.Preference.EffectiveUsageRefreshIntervalSeconds
                .ToString(CultureInfo.InvariantCulture);
            MaxConcurrentAgentsText = state.Preference.EffectiveMaxConcurrentAgents
                .ToString(CultureInfo.InvariantCulture);
            MaxConcurrentTasksText = state.Preference.EffectiveMaxConcurrentTasks
                .ToString(CultureInfo.InvariantCulture);
            MaxConcurrentReviewsText = state.Preference.EffectiveMaxConcurrentReviews
                .ToString(CultureInfo.InvariantCulture);

            ConnectedAiItems = RuntimeUsagePresenter.BuildConnectedAiItems(
                snapshots, state.Preference, _checkingProfiles, IsCheckingCodex, IsCheckingGemini, IsRuntimeBusy);
            var indicators = RuntimeUsagePresenter.BuildStatusIndicators(
                snapshots, state.Preference.AllowCreditsOverage, state.Preference);
            if (!RuntimeUsageIndicators.SequenceEqual(indicators))
            {
                RuntimeUsageIndicators = indicators;
                RuntimeUsageIndicatorGroups = RuntimeUsagePresenter.BuildStatusGroups(indicators);
            }

            RefreshUsagePresentation(state);
        }
        finally
        {
            _applyingState = false;
        }
    }

    [RelayCommand]
    private void ChooseConnectProvider(RuntimeKind runtime)
    {
        ConnectDialogProvider = runtime;
        AcpFormError = null;
    }

    [RelayCommand]
    private void ApplyAcpPreset(string preset)
    {
        var isPi = string.Equals(preset, "pi", StringComparison.OrdinalIgnoreCase);
        EditingAcpProfileId = null;
        AcpFormError = null;
        AcpDisplayName = isPi ? "Pi" : "";
        AcpExecutable = isPi ? "pi-acp" : "";
        AcpArguments = "";
    }

    [RelayCommand]
    private void BeginEditAcpProfile(Guid profileId)
    {
        var profile = _runtime.State.Preference.Profiles?.FirstOrDefault(item => item.Id == profileId);
        if (profile is null || profile.Runtime != RuntimeKind.Acp)
        {
            return;
        }

        ConnectDialogProvider = RuntimeKind.Acp;
        EditingAcpProfileId = profile.Id;
        AcpDisplayName = profile.DisplayName ?? "";
        AcpExecutable = profile.Executable ?? "";
        AcpArguments = profile.Arguments is { Count: > 0, }
            ? string.Join(' ', profile.Arguments)
            : "";
        AcpUserManagedAcknowledged = profile.UserManagedBillingAcknowledged;
        AcpFormError = null;
    }

    [RelayCommand]
    private async Task SaveAcpProfileAsync(CancellationToken cancellationToken)
    {
        AcpFormError = null;
        if (!CanSaveAcpProfile)
        {
            AcpFormError = Localization.Agents.AcpUserManagedAck;
            return;
        }

        IsRuntimeBusy = true;
        try
        {
            var args = ParseCommandArguments(AcpArguments);
            var profile = new RuntimeAccountProfile(
                EditingAcpProfileId ?? Guid.Empty,
                RuntimeKind.Acp,
                BillingMode: RuntimeBillingMode.UserManaged,
                DisplayName: AcpDisplayName.Trim(),
                Executable: AcpExecutable.Trim(),
                Arguments: args,
                UserManagedBillingAcknowledged: AcpUserManagedAcknowledged);
            var state = await _runtime.SaveExternalProfileAsync(profile, cancellationToken).ConfigureAwait(true);
            ApplyState(state);
            EditingAcpProfileId = null;
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            AcpFormError = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private static string[] ParseCommandArguments(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return Array.Empty<string>();
        }

        var args = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        foreach (var ch in raw.Trim())
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }

            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    args.Add(current.ToString());
                    current.Clear();
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            args.Add(current.ToString());
        }

        return args.ToArray();
    }

    [RelayCommand]
    private async Task RefreshAiProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        _checkingProfiles.Add(profileId);
        IsRuntimeBusy = true;
        ConnectedAiItems = RuntimeUsagePresenter.BuildConnectedAiItems(
            _runtime.State.AllRuntimes, _runtime.State.Preference, _checkingProfiles,
            IsCheckingCodex, IsCheckingGemini, IsRuntimeBusy);
        try
        {
            var state = await Task.Run(() => _runtime.RefreshProfileAsync(profileId, cancellationToken), cancellationToken)
                .ConfigureAwait(true);
            ApplyState(state);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Next refresh supplies current state.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            AccountDiagnostic = Localization.Agents.CheckFailureDiagnostic;
        }
        finally
        {
            _checkingProfiles.Remove(profileId);
            IsRuntimeBusy = false;
            ConnectedAiItems = RuntimeUsagePresenter.BuildConnectedAiItems(
                _runtime.State.AllRuntimes, _runtime.State.Preference, _checkingProfiles,
                IsCheckingCodex, IsCheckingGemini, IsRuntimeBusy);
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AddAiProfileAsync(CancellationToken cancellationToken)
    {
        var runtime = ConnectDialogProvider;
        var initialStatus = runtime == RuntimeKind.Gemini
            ? Localization.Agents.StartingGeminiSignIn
            : Localization.Agents.StartingSignIn;
        await RunSignInFlowAsync(
            initialStatus,
            (browser, token) => _runtime.AddProfileAsync(runtime, browser, token),
            cancellationToken).ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task ReconnectAiProfileAsync(Guid profileId, CancellationToken cancellationToken)
    {
        await RunSignInFlowAsync(
            Localization.Agents.StartingSignIn,
            (browser, token) => _runtime.ReconnectProfileAsync(profileId, browser, token),
            cancellationToken).ConfigureAwait(true);
    }

    private async Task RunSignInFlowAsync(
        string initialStatus,
        Func<IProgress<Uri>, CancellationToken, Task<RuntimeSettingsState>> operation,
        CancellationToken cancellationToken)
    {
        IsRuntimeBusy = true;
        SignInStatus = initialStatus;
        try
        {
            var browser = new Progress<Uri>(uri =>
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                SignInUri = uri;
                OpenSignInBrowser();
            });
            ApplyState(await operation(browser, cancellationToken).ConfigureAwait(true));
        }
        catch (OperationCanceledException)
        {
            if (!_stopping)
            {
                ApplyState(await _runtime.RefreshAsync(CancellationToken.None).ConfigureAwait(true));
            }
        }
        finally
        {
            SignInUri = null;
            SignInStatus = "";
            IsRuntimeBusy = false;
        }
    }

    private Task SaveAllowCreditsOverageAsync(bool allowCreditsOverage)
    {
        return UpdatePreferenceAsync(current => current with { AllowCreditsOverage = allowCreditsOverage, });
    }

    internal async Task SetProfileCreditsOverageAsync(Guid profileId, bool allowCreditsOverage)
    {
        IsRuntimeBusy = true;
        try
        {
            ApplyState(await _runtime.SetProfileCreditsOverageAsync(profileId, allowCreditsOverage, CancellationToken.None)
                .ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            AccountDiagnostic = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private Task SaveUsageRefreshIntervalAsync(int seconds)
    {
        var storedValue = seconds == RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS ? (int?)null : seconds;
        return UpdatePreferenceAsync(current => current with { UsageRefreshIntervalSeconds = storedValue, });
    }

    private async Task UpdatePreferenceAsync(Func<RuntimePreference, RuntimePreference> transform)
    {
        IsRuntimeBusy = true;
        try
        {
            var next = transform(_runtime.State.Preference);
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            AccountDiagnostic = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private TimeSpan GetPopupRefreshCooldown(RuntimePreference preference)
    {
        var interval = preference.EffectiveUsageRefreshIntervalSeconds;
        if (interval <= 0)
        {
            return _runtimeOptions.UsagePopupMinCooldown;
        }

        var divisor = Math.Max(1, _runtimeOptions.UsagePopupCooldownDivisor);
        var minSeconds = _runtimeOptions.UsagePopupMinCooldown.TotalSeconds;
        var maxSeconds = Math.Max(minSeconds, _runtimeOptions.UsagePopupMaxCooldown.TotalSeconds);
        return TimeSpan.FromSeconds(Math.Clamp((double)interval / divisor, minSeconds, maxSeconds));
    }

    [RelayCommand]
    private async Task CheckConnectionAsync(CancellationToken cancellationToken)
    {
        IsCheckingCodex = true;
        IsCheckingGemini = true;
        IsRuntimeBusy = true;
        try
        {
            var state = await Task.Run(() => _runtime.RefreshAsync(cancellationToken), cancellationToken).ConfigureAwait(true);
            ApplyState(state);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The next refresh supplies current state.
        }
        catch (Exception exception) when (IsRuntimeCheckFailure(exception))
        {
            ReportRuntimeCheckFailure();
        }
        finally
        {
            IsCheckingCodex = false;
            IsCheckingGemini = false;
            IsRuntimeBusy = false;
        }
    }

    private void ReportRuntimeCheckFailure()
    {
        IsCheckingCodex = false;
        IsCheckingGemini = false;
        AccountStatus = Localization.Agents.ConnectionFailed;
        AccountDiagnostic = Localization.Agents.CheckFailureDiagnostic;
    }

    [RelayCommand]
    private void OpenSignInBrowser()
    {
        if (SignInUri is not { } uri)
        {
            return;
        }

        try
        {
            using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true, });
            SignInStatus = Localization.Agents.ContinueSignInInBrowser;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            SignInStatus = Localization.Agents.OpenBrowserFailed;
        }
    }
}