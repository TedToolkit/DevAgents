// -----------------------------------------------------------------------
// <copyright file="NotificationSettingsViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class NotificationSettingsViewModel : ObservableObject, IDisposable
{
    private readonly INotificationService? _notifications;

    private bool _stopping;

    private bool _applyingNotificationState;

    private NotificationSettings? _lastAppliedNotificationSettings;

    private Task _notificationRuleSave = Task.CompletedTask;

    public NotificationSettingsViewModel(INotificationService? notifications)
    {
        _notifications = notifications;
        RefreshLocalization();
        ReloadSettings();
    }

    public EmailAccountViewModel Email { get; } = new();

    [ObservableProperty]
    public partial bool NotificationsEnabled { get; set; }

    [ObservableProperty]
    public partial int NotificationPrivacyLevelIndex { get; set; }

    [ObservableProperty]
    public partial bool IsEmailEditorOpen { get; set; }

    [ObservableProperty]
    public partial string? NotificationFlyoutError { get; set; }

    [ObservableProperty]
    public partial bool NotifyActionRequired { get; set; } = true;

    [ObservableProperty]
    public partial bool NotifyTaskFailed { get; set; } = true;

    [ObservableProperty]
    public partial bool NotifyTaskCompleted { get; set; } = true;

    [ObservableProperty]
    public partial bool NotifyOperationalBlocker { get; set; } = true;

    [ObservableProperty]
    public partial bool NotifyInformational { get; set; }

    [ObservableProperty]
    public partial bool SuppressNotificationsWhenFocused { get; set; } = true;

    [ObservableProperty]
    public partial int NotificationGracePeriodSeconds { get; set; } = 60;

    [ObservableProperty]
    public partial int NotificationCoalesceWindowSeconds { get; set; } = 30;

    [ObservableProperty]
    public partial bool QuietHoursEnabled { get; set; }

    [ObservableProperty]
    public partial int QuietHoursStartHour { get; set; } = 22;

    [ObservableProperty]
    public partial int QuietHoursStartMinute { get; set; }

    [ObservableProperty]
    public partial int QuietHoursEndHour { get; set; } = 8;

    [ObservableProperty]
    public partial int QuietHoursEndMinute { get; set; }

    [ObservableProperty]
    public partial bool QuietHoursRollIntoDigest { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDigestWeeklySelected))]
    [NotifyPropertyChangedFor(nameof(IsDigestScheduleActive))]
    public partial int DigestFrequencyIndex { get; set; }

    [ObservableProperty]
    public partial int DigestWeeklyDayIndex { get; set; } = (int)DayOfWeek.Monday;

    [ObservableProperty]
    public partial int DigestLocalHour { get; set; } = 18;

    [ObservableProperty]
    public partial int DigestLocalMinute { get; set; }

    [ObservableProperty]
    public partial bool DigestSkipWhenEmpty { get; set; } = true;

    [ObservableProperty]
    public partial string DigestLastSentSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool IsNotificationBusy { get; set; }

    [ObservableProperty]
    public partial string? NotificationStatus { get; set; }

    [ObservableProperty]
    public partial string? NotificationError { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> NotificationPrivacyOptions { get; set; } = BuildPrivacyOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> DigestFrequencyOptions { get; set; } = BuildDigestFrequencyOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> DigestWeeklyDayOptions { get; set; } = BuildWeeklyDayOptions();

    public bool IsDigestWeeklySelected
    {
        get
        {
            return DigestFrequencyIndex == (int)NotificationDigestFrequency.Weekly;
        }
    }

    public bool IsDigestScheduleActive
    {
        get
        {
            return DigestFrequencyIndex != (int)NotificationDigestFrequency.Off;
        }
    }

    internal void SetWindowFocused(bool isFocused)
    {
        _notifications?.SetWindowFocused(isFocused);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(NotificationsEnabled)
            or nameof(NotificationPrivacyLevelIndex)
            or nameof(NotifyActionRequired)
            or nameof(NotifyTaskFailed)
            or nameof(NotifyTaskCompleted)
            or nameof(NotifyOperationalBlocker)
            or nameof(NotifyInformational)
            or nameof(SuppressNotificationsWhenFocused)
            or nameof(NotificationGracePeriodSeconds)
            or nameof(NotificationCoalesceWindowSeconds)
            or nameof(QuietHoursEnabled)
            or nameof(QuietHoursStartHour)
            or nameof(QuietHoursStartMinute)
            or nameof(QuietHoursEndHour)
            or nameof(QuietHoursEndMinute)
            or nameof(QuietHoursRollIntoDigest)
            or nameof(DigestFrequencyIndex)
            or nameof(DigestWeeklyDayIndex)
            or nameof(DigestLocalHour)
            or nameof(DigestLocalMinute)
            or nameof(DigestSkipWhenEmpty))
        {
            QueueRuleSettingsSave();
        }

        base.OnPropertyChanged(e);
    }

    internal void StartMonitoring()
    {
        if (_stopping || _notifications is null)
        {
            return;
        }

        _notifications.Changed -= NotificationSettingsChanged;
        _notifications.Changed += NotificationSettingsChanged;
    }

    public void Dispose()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        if (_notifications is null)
        {
            return;
        }

        _notifications.Changed -= NotificationSettingsChanged;
    }

    [RelayCommand]
    private void OpenEmailEditor()
    {
        ResetEditor();
        NotificationError = null;
        IsEmailEditorOpen = true;
    }

    [RelayCommand]
    private void CancelEditEmailAccount()
    {
        ResetEditor();
        IsEmailEditorOpen = false;
    }

    private void ResetEditor()
    {
        ReloadSettings();
        Email.ResetEmailSecretEditor();
        NotificationFlyoutError = null;
    }

    private void ReloadSettings()
    {
        if (_notifications is null)
        {
            return;
        }

        ApplyNotificationState(_notifications.State);
    }

    private void NotificationSettingsChanged(object? sender, NotificationSettingsChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_stopping)
            {
                return;
            }

            if (IsEmailEditorOpen || Equals(args.State.Settings, _lastAppliedNotificationSettings))
            {
                _lastAppliedNotificationSettings = args.State.Settings;
                ApplyNotificationDeliveryStatus(args.State);
                return;
            }

            ApplyNotificationState(args.State);
        });
    }

    private void ApplyNotificationState(NotificationSettingsState state)
    {
        _applyingNotificationState = true;
        try
        {
            _lastAppliedNotificationSettings = state.Settings;
            var settings = state.Settings;
            var email = settings.EffectiveEmail;
            var quiet = settings.EffectiveQuietHours;
            var digest = settings.EffectiveDigest;

            NotificationsEnabled = settings.Enabled;
            NotificationPrivacyLevelIndex = (int)settings.PrivacyLevel;
            Email.Load(email);

            NotifyActionRequired = (settings.EnabledCategories & NotificationEventCategory.ActionRequired) != 0;
            NotifyTaskFailed = (settings.EnabledCategories & NotificationEventCategory.TaskFailed) != 0;
            NotifyTaskCompleted = (settings.EnabledCategories & NotificationEventCategory.TaskCompleted) != 0;
            NotifyOperationalBlocker = (settings.EnabledCategories & NotificationEventCategory.OperationalBlocker) != 0;
            NotifyInformational = (settings.EnabledCategories & NotificationEventCategory.Informational) != 0;

            SuppressNotificationsWhenFocused = settings.SuppressWhenWindowFocused;
            NotificationGracePeriodSeconds = settings.GracePeriodSeconds;
            NotificationCoalesceWindowSeconds = settings.CoalesceWindowSeconds;

            QuietHoursEnabled = quiet.Enabled;
            QuietHoursStartHour = quiet.StartHour;
            QuietHoursStartMinute = quiet.StartMinute;
            QuietHoursEndHour = quiet.EndHour;
            QuietHoursEndMinute = quiet.EndMinute;
            QuietHoursRollIntoDigest = quiet.RollIntoNextDigest;

            DigestFrequencyIndex = (int)digest.Frequency;
            DigestWeeklyDayIndex = (int)digest.WeeklyDay;
            DigestLocalHour = digest.LocalHour;
            DigestLocalMinute = digest.LocalMinute;
            DigestSkipWhenEmpty = digest.SkipWhenEmpty;

            ApplyNotificationDeliveryStatus(state);
        }
        finally
        {
            _applyingNotificationState = false;
        }
    }

    private void ApplyNotificationDeliveryStatus(NotificationSettingsState state)
    {
        Email.ApplyDeliveryStatus(state);
        DigestLastSentSummary = FormatLastDigestSent(state.Settings.EffectiveDigest.LastSentAtUtc);

        if (!string.IsNullOrWhiteSpace(state.Error))
        {
            NotificationError = state.Error;
        }
        else if (state.LastEmailDelivery is { Succeeded: false, LastError: { Length: > 0, } deliveryError, })
        {
            NotificationError = deliveryError;
        }
    }

    private NotificationSettings BuildRuleSettings(
        NotificationSettings? existing,
        EmailNotificationSettings email,
        bool? enableGlobalOverride = null)
    {
        var categories = NotificationEventCategory.None;
        if (NotifyActionRequired)
        {
            categories |= NotificationEventCategory.ActionRequired;
        }

        if (NotifyTaskFailed)
        {
            categories |= NotificationEventCategory.TaskFailed;
        }

        if (NotifyTaskCompleted)
        {
            categories |= NotificationEventCategory.TaskCompleted;
        }

        if (NotifyOperationalBlocker)
        {
            categories |= NotificationEventCategory.OperationalBlocker;
        }

        if (NotifyInformational)
        {
            categories |= NotificationEventCategory.Informational;
        }

        var quiet = new NotificationQuietHoursSettings(
            QuietHoursEnabled,
            QuietHoursStartHour,
            QuietHoursStartMinute,
            QuietHoursEndHour,
            QuietHoursEndMinute,
            QuietHoursRollIntoDigest);
        var digest = new NotificationDigestSettings(
            (NotificationDigestFrequency)Math.Clamp(DigestFrequencyIndex, 0, (int)NotificationDigestFrequency.Weekly),
            (DayOfWeek)Math.Clamp(DigestWeeklyDayIndex, 0, 6),
            DigestLocalHour,
            DigestLocalMinute,
            DigestSkipWhenEmpty,
            existing?.EffectiveDigest.LastSentAtUtc);

        return new(
            enableGlobalOverride ?? NotificationsEnabled,
            categories,
            (NotificationPrivacyLevel)Math.Clamp(NotificationPrivacyLevelIndex, 0, (int)NotificationPrivacyLevel.Minimal),
            SuppressNotificationsWhenFocused,
            NotificationGracePeriodSeconds,
            NotificationCoalesceWindowSeconds,
            email,
            quiet,
            digest,
            existing?.ProjectOverrides);
    }

    private void QueueRuleSettingsSave()
    {
        if (_applyingNotificationState || _notifications is null)
        {
            return;
        }

        var current = _notifications.State.Settings;
        var updated = BuildRuleSettings(current, current.EffectiveEmail);
        _lastAppliedNotificationSettings = updated;
        _notificationRuleSave = SaveRuleSettingsAfterAsync(_notificationRuleSave, updated);
    }

    private async Task SaveRuleSettingsAfterAsync(Task previous, NotificationSettings updated)
    {
        await previous.ConfigureAwait(true);
        if (_notifications is null || _stopping)
        {
            return;
        }

        var state = await _notifications.UpdateSettingsAsync(updated).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(state.Error))
        {
            return;
        }

        NotificationError = state.Error;
    }

    [RelayCommand]
    private Task ConnectEmailAccountAsync()
    {
        return RunActionAsync(async service =>
        {
            NotificationFlyoutError = null;
            var hasEmail = !string.IsNullOrWhiteSpace(Email.FromAddress);
            var enableGlobal = (!Email.HasConfiguredEmailAccount && hasEmail) || NotificationsEnabled;
            var current = service.State.Settings;
            var draft = BuildRuleSettings(current, Email.BuildDraft(current.EffectiveEmail, hasEmail), enableGlobal);
            var state = await service.UpdateSettingsAsync(draft, Email.DraftSecret, clearSecret: false).ConfigureAwait(true);
            Email.ResetEmailSecretEditor();
            ApplyNotificationState(state);
            if (string.IsNullOrWhiteSpace(state.Error))
            {
                IsEmailEditorOpen = false;
            }
            else
            {
                NotificationFlyoutError = state.Error;
            }
        });
    }

    [RelayCommand]
    private Task RemoveEmailAccountAsync()
    {
        return RunActionAsync(async service =>
        {
            NotificationFlyoutError = null;
            var existing = service.State.Settings;
            var clearedEmail = new EmailNotificationSettings(
                Enabled: false,
                Preset: EmailProviderPreset.Gmail,
                SmtpHost: "smtp.gmail.com",
                SmtpPort: 587,
                SecurityMode: EmailSmtpSecurityMode.StartTls);
            var updated = existing with { Email = clearedEmail, };
            var state = await service.UpdateSettingsAsync(updated, null, clearSecret: true).ConfigureAwait(true);
            Email.ResetEmailSecretEditor();
            IsEmailEditorOpen = false;
            ApplyNotificationState(state);
            if (string.IsNullOrWhiteSpace(state.Error))
            {
                return;
            }

            NotificationError = state.Error;
        });
    }

    [RelayCommand]
    private Task SendTestEmailAsync()
    {
        return SendAsync(service =>
        {
            if (!IsEmailEditorOpen)
            {
                return service.SendTestEmailAsync();
            }

            var current = service.State.Settings;
            var draft = BuildRuleSettings(current, Email.BuildDraft(current.EffectiveEmail, enabled: true));
            return service.SendTestEmailAsync(draft, Email.DraftSecret);
        });
    }

    [RelayCommand]
    private Task SendDigestNowAsync()
    {
        return SendAsync(service => service.SendDigestNowAsync());
    }

    private Task SendAsync(Func<INotificationService, Task<NotificationTestResult>> send)
    {
        return RunActionAsync(async service =>
        {
            var result = await send(service).ConfigureAwait(true);
            NotificationError = result.Succeeded ? null : result.Message;
            NotificationStatus = result.Succeeded ? result.Message : null;
        });
    }

    private async Task RunActionAsync(Func<INotificationService, Task> action)
    {
        if (_notifications is null || IsNotificationBusy)
        {
            return;
        }

        IsNotificationBusy = true;
        NotificationError = null;
        NotificationStatus = null;
        try
        {
            await action(_notifications).ConfigureAwait(true);
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    internal void RefreshLocalization()
    {
        Email.RefreshLocalization();
        NotificationPrivacyOptions = BuildPrivacyOptions();
        DigestFrequencyOptions = BuildDigestFrequencyOptions();
        DigestWeeklyDayOptions = BuildWeeklyDayOptions();
        if (_notifications is not null)
        {
            ApplyNotificationDeliveryStatus(_notifications.State);
        }
        else
        {
            DigestLastSentSummary = FormatLastDigestSent(null);
        }
    }

    private static string FormatLastDigestSent(DateTimeOffset? lastSentAtUtc)
    {
        if (lastSentAtUtc is null)
        {
            return Localization.Notifications.LastSentNever;
        }

        var local = lastSentAtUtc.Value.ToLocalTime();
        return string.Format(CultureInfo.CurrentCulture, "Last digest: {0:yyyy-MM-dd HH:mm}", local);
    }

    private static IReadOnlyList<string> BuildPrivacyOptions()
    {
        return
        [
            Localization.Notifications.PrivacyStandard,
            Localization.Notifications.PrivacyMinimal,
        ];
    }

    private static IReadOnlyList<string> BuildDigestFrequencyOptions()
    {
        return
        [
            Localization.Notifications.DigestOff,
            Localization.Notifications.DigestDaily,
            Localization.Notifications.DigestWeekly,
        ];
    }

    private static string[] BuildWeeklyDayOptions()
    {
        return CultureInfo.CurrentCulture.DateTimeFormat.DayNames;
    }
}