// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Runtime.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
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
    public partial IReadOnlyList<RuntimeOption> ModelOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedModel { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RuntimeOption> EffortOptions { get; set; } = [];

    [ObservableProperty]
    public partial RuntimeOption? SelectedEffort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshRuntime))]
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
    public partial IReadOnlyList<LocalizedOption<RuntimeKind>> SelectableRuntimes { get; set; } = [];

    [ObservableProperty]
    public partial LocalizedOption<RuntimeKind>? SelectedRuntime { get; set; }

    [ObservableProperty]
    public partial string UsageRefreshIntervalText { get; set; } = RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS
        .ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string AgentExecutionTimeoutText { get; set; } = RuntimePreference.DEFAULT_AGENT_EXECUTION_TIMEOUT_MINUTES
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

    [ObservableProperty]
    public partial string DispatchStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool CanRun { get; set; }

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
            DispatchStatus = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    public bool TryRefreshUsageOnPopupOpen(DateTimeOffset? now = null)
    {
        if (!CanRefreshRuntime)
        {
            return false;
        }

        var cooldown = GetPopupRefreshCooldown();
        var current = now ?? DateTimeOffset.UtcNow;
        if (current - _lastPopupRefreshTriggeredAt < cooldown)
        {
            return false;
        }

        var snapshots = _runtime.State.AllRuntimes;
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

    partial void OnSelectedRuntimeChanged(LocalizedOption<RuntimeKind>? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(value.Value, null, null);
        }
    }

    partial void OnSelectedModelChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(SelectedRuntime?.Value ?? RuntimeKind.Codex, value.Id, null);
        }
    }

    partial void OnSelectedEffortChanged(RuntimeOption? value)
    {
        if (!_applyingState && value is not null)
        {
            _preferenceSave = SavePreferenceAsync(
                SelectedRuntime?.Value ?? RuntimeKind.Codex, SelectedModel?.Id, value.Id);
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

    partial void OnAgentExecutionTimeoutTextChanged(string value)
    {
        if (_applyingState)
        {
            return;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            || parsed < 1)
        {
            _applyingState = true;
            try
            {
                AgentExecutionTimeoutText = _runtime.State.Preference.EffectiveAgentExecutionTimeoutMinutes
                    .ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                _applyingState = false;
            }

            return;
        }

        _preferenceSave = SaveAgentExecutionTimeoutAsync(parsed);
    }

    private void RuntimeChanged(object? sender, RuntimeStateChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyState(_runtime.State);
            _ = RefreshApplicationChatAgentRoleAsync();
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

            var selectable = new List<LocalizedOption<RuntimeKind>>();
            foreach (var item in snapshots)
            {
                if (selectable.All(existing => existing.Value != item.Runtime))
                {
                    selectable.Add(new(item.Runtime, RuntimeUsagePresenter.FormatRuntimeName(item.Runtime)));
                }
            }

            if (selectable.All(existing => existing.Value != state.Preference.Runtime))
            {
                selectable.Add(new(state.Preference.Runtime, RuntimeUsagePresenter.FormatRuntimeName(state.Preference.Runtime)));
            }

            SelectableRuntimes = selectable;
            SelectedRuntime = selectable.FirstOrDefault(item => item.Value == state.Preference.Runtime);
            UsageRefreshIntervalText = state.Preference.EffectiveUsageRefreshIntervalSeconds
                .ToString(CultureInfo.InvariantCulture);
            AgentExecutionTimeoutText = state.Preference.EffectiveAgentExecutionTimeoutMinutes
                .ToString(CultureInfo.InvariantCulture);

            var models = new List<RuntimeOption>() { new(null, Localization.Agents.RuntimeDefault), };
            models.AddRange(snapshot.Models.Select(model => new RuntimeOption(model.Id, model.DisplayName)));
            if (state.Preference.ModelId is { } saved && models.All(model => model.Id != saved))
            {
                models.Add(new(saved, Localization.Agents.OptionUnavailable(saved)));
            }

            ModelOptions = models;
            SelectedModel = models.FirstOrDefault(model => model.Id == state.Preference.ModelId);
            ApplyEfforts(snapshot, state.Preference);

            ConnectedAiItems = RuntimeUsagePresenter.BuildConnectedAiItems(
                snapshots, state.Preference, _checkingProfiles, IsCheckingCodex, IsCheckingGemini, IsRuntimeBusy);
            RuntimeUsageIndicators = RuntimeUsagePresenter.BuildStatusIndicators(snapshots);
            RuntimeUsageIndicatorGroups = RuntimeUsagePresenter.BuildStatusGroups(RuntimeUsageIndicators);
            UsagePopupSections = RuntimeUsagePresenter.BuildPopupSections(snapshots, DateTimeOffset.UtcNow);
            DispatchStatus = state.PreferenceError ?? state.DispatchDiagnostic ?? Localization.Agents.DispatchAvailable;
            CanRun = state.CanRunManually;
        }
        finally
        {
            _applyingState = false;
        }
    }

    private void ApplyEfforts(RuntimeSnapshot snapshot, RuntimePreference preference)
    {
        var model = preference.ModelId is null
            ? snapshot.Models.FirstOrDefault(item => item.IsDefault)
            : snapshot.Models.FirstOrDefault(item => item.Id == preference.ModelId);
        var efforts = new List<RuntimeOption>() { new(null, Localization.Agents.RuntimeDefault), };
        if (model is not null)
        {
            efforts.AddRange(model.ReasoningEfforts.Select(value => new RuntimeOption(value, value)));
        }

        if (preference.ReasoningEffort is { } saved && efforts.All(effort => effort.Id != saved))
        {
            efforts.Add(new(saved, Localization.Agents.OptionUnavailable(saved)));
        }

        EffortOptions = efforts;
        SelectedEffort = efforts.FirstOrDefault(effort => effort.Id == preference.ReasoningEffort);
    }

    [RelayCommand]
    private void ChooseConnectProvider(RuntimeKind runtime)
    {
        ConnectDialogProvider = runtime;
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
            DispatchStatus = Localization.Agents.CheckFailureDiagnostic;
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

    private async Task SavePreferenceAsync(
        RuntimeKind runtime, string? model, string? effort, Guid? selectedProfileId = null)
    {
        IsRuntimeBusy = true;
        try
        {
            var current = _runtime.State.Preference;
            var next = current with
            {
                Runtime = runtime,
                ModelId = model,
                ReasoningEffort = effort,
                SelectedProfileId = selectedProfileId ?? current.SelectedProfileId,
            };
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            DispatchStatus = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private async Task SaveUsageRefreshIntervalAsync(int seconds)
    {
        IsRuntimeBusy = true;
        try
        {
            var current = _runtime.State.Preference;
            var storedValue = seconds == RuntimePreference.DEFAULT_USAGE_REFRESH_INTERVAL_SECONDS
                ? (int?)null
                : seconds;
            var next = current with { UsageRefreshIntervalSeconds = storedValue, };
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            DispatchStatus = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private async Task SaveAgentExecutionTimeoutAsync(int minutes)
    {
        IsRuntimeBusy = true;
        try
        {
            var current = _runtime.State.Preference;
            var storedValue = minutes == RuntimePreference.DEFAULT_AGENT_EXECUTION_TIMEOUT_MINUTES
                ? (int?)null
                : minutes;
            var next = current with { AgentExecutionTimeoutMinutes = storedValue, };
            ApplyState(await _runtime.SetPreferenceAsync(next, CancellationToken.None).ConfigureAwait(true));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
        {
            DispatchStatus = exception.Message;
        }
        finally
        {
            IsRuntimeBusy = false;
        }
    }

    private TimeSpan GetPopupRefreshCooldown()
    {
        var interval = _runtime.State.Preference.EffectiveUsageRefreshIntervalSeconds;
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
        DispatchStatus = AccountDiagnostic;
        CanRun = false;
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