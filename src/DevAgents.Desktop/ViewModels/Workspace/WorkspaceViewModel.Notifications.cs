// -----------------------------------------------------------------------
// <copyright file="WorkspaceViewModel.Notifications.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;

using Avalonia.Threading;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class WorkspaceViewModel
{
    private bool _applyingNotificationState;

    private NotificationSettings? _lastAppliedNotificationSettings;

    private Task _notificationRuleSave = Task.CompletedTask;

    [ObservableProperty]
    public partial bool NotificationsEnabled { get; set; }

    [ObservableProperty]
    public partial int NotificationPrivacyLevelIndex { get; set; }

    [ObservableProperty]
    public partial bool EmailNotificationsEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmtpPresetSelected))]
    [NotifyPropertyChangedFor(nameof(IsResendPresetSelected))]
    [NotifyPropertyChangedFor(nameof(ShowEmailNextStep))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    [NotifyPropertyChangedFor(nameof(EmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(ShowEmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(EmailDetectionSummary))]
    [NotifyPropertyChangedFor(nameof(ShowRecipientOnMainCard))]
    [NotifyPropertyChangedFor(nameof(ShowRecipientInAdvanced))]
    [NotifyPropertyChangedFor(nameof(EmailSecretLabel))]
    [NotifyPropertyChangedFor(nameof(EmailSecretPlaceholder))]
    [NotifyPropertyChangedFor(nameof(EmailProviderHelpHint))]
    [NotifyPropertyChangedFor(nameof(EmailProviderHelpLinkText))]
    [NotifyPropertyChangedFor(nameof(EmailProviderHelpUrl))]
    [NotifyPropertyChangedFor(nameof(HasEmailProviderHelpUrl))]
    public partial int EmailProviderPresetIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(ShowEmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(EmailDetectionSummary))]
    public partial string EmailSmtpHost { get; set; } = "smtp.gmail.com";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(EmailDetectionSummary))]
    public partial int EmailSmtpPort { get; set; } = 587;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmailPresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(EmailDetectionSummary))]
    public partial int EmailSecurityModeIndex { get; set; } = (int)EmailSmtpSecurityMode.StartTls;

    [ObservableProperty]
    public partial string EmailUsername { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidEmailAddress))]
    [NotifyPropertyChangedFor(nameof(ShowEmailNextStep))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    [NotifyPropertyChangedFor(nameof(EmailDetectionSummary))]
    public partial string EmailFromAddress { get; set; } = "";

    [ObservableProperty]
    public partial string EmailFromDisplayName { get; set; } = "DevAgents";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmailRecipientInput))]
    [NotifyPropertyChangedFor(nameof(ShowRecipientInAdvanced))]
    public partial bool EmailSendToSelf { get; set; } = true;

    [ObservableProperty]
    public partial bool IsEmailAdvancedExpanded { get; set; }

    [ObservableProperty]
    public partial string EmailToAddress { get; set; } = "";

    [ObservableProperty]
    public partial string EmailSecretInput { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmailSecretPasswordChar))]
    public partial bool RevealEmailSecret { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSavedEmailSecretChip))]
    [NotifyPropertyChangedFor(nameof(ShowEmailSecretEditor))]
    [NotifyPropertyChangedFor(nameof(ShowCancelReplaceEmailSecret))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    public partial bool HasStoredEmailSecret { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSavedEmailSecretChip))]
    [NotifyPropertyChangedFor(nameof(ShowEmailSecretEditor))]
    [NotifyPropertyChangedFor(nameof(ShowCancelReplaceEmailSecret))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    public partial bool IsReplacingEmailSecret { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSavedEmailRow))]
    [NotifyPropertyChangedFor(nameof(ShowEmptyEmailState))]
    [NotifyPropertyChangedFor(nameof(EmailEditorTitle))]
    [NotifyPropertyChangedFor(nameof(EmailConnectButtonText))]
    public partial bool HasConfiguredEmailAccount { get; set; }

    [ObservableProperty]
    public partial bool IsEmailEditorOpen { get; set; }

    [ObservableProperty]
    public partial string? NotificationFlyoutError { get; set; }

    [ObservableProperty]
    public partial string SavedEmailAddressDisplay { get; set; } = "";

    [ObservableProperty]
    public partial string SavedEmailSummaryDisplay { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmailAccountConnected { get; set; }

    [ObservableProperty]
    public partial string EmailResendEndpoint { get; set; } = "https://api.resend.com/emails";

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
    public partial IReadOnlyList<string> EmailProviderPresetOptions { get; set; } = BuildPresetOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> EmailSecurityModeOptions { get; set; } = BuildSecurityOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> DigestFrequencyOptions { get; set; } = BuildDigestFrequencyOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> DigestWeeklyDayOptions { get; set; } = BuildWeeklyDayOptions();

    public bool ShowSavedEmailRow
    {
        get
        {
            return HasConfiguredEmailAccount;
        }
    }

    public bool ShowEmptyEmailState
    {
        get
        {
            return !HasConfiguredEmailAccount;
        }
    }

    public bool ShowSavedEmailSecretChip
    {
        get
        {
            return HasStoredEmailSecret && !IsReplacingEmailSecret;
        }
    }

    public bool ShowEmailSecretEditor
    {
        get
        {
            return !HasStoredEmailSecret || IsReplacingEmailSecret;
        }
    }

    public bool ShowCancelReplaceEmailSecret
    {
        get
        {
            return HasStoredEmailSecret && IsReplacingEmailSecret;
        }
    }

    public string EmailEditorTitle
    {
        get
        {
            return HasConfiguredEmailAccount
                ? Localization.Notifications.EditEmailTitle
                : Localization.Notifications.AddEmail;
        }
    }

    public string EmailConnectButtonText
    {
        get
        {
            return HasConfiguredEmailAccount
                ? Localization.Notifications.UpdateEmail
                : Localization.Common.Connect;
        }
    }

    public char EmailSecretPasswordChar
    {
        get
        {
            return RevealEmailSecret ? '\0' : '•';
        }
    }

    public bool IsSmtpPresetSelected
    {
        get
        {
            return EmailProviderPresetIndex != (int)EmailProviderPreset.ResendApi;
        }
    }

    public bool IsResendPresetSelected
    {
        get
        {
            return EmailProviderPresetIndex == (int)EmailProviderPreset.ResendApi;
        }
    }

    public bool ShowEmailRecipientInput
    {
        get
        {
            return !EmailSendToSelf;
        }
    }

    public bool ShowRecipientOnMainCard
    {
        get
        {
            return IsResendPresetSelected;
        }
    }

    public bool ShowRecipientInAdvanced
    {
        get
        {
            return !IsResendPresetSelected && !EmailSendToSelf;
        }
    }

    public bool ShowEmailPresetServerSummary
    {
        get
        {
            return IsSmtpPresetSelected
                && EmailProviderPresetIndex != (int)EmailProviderPreset.CustomSmtp
                && !string.IsNullOrWhiteSpace(EmailSmtpHost);
        }
    }

    public bool HasValidEmailAddress
    {
        get
        {
            var trimmed = EmailFromAddress.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.Any(char.IsWhiteSpace))
            {
                return false;
            }

            var atIndex = trimmed.IndexOf('@', StringComparison.Ordinal);
            if (atIndex <= 0 || atIndex == trimmed.Length - 1)
            {
                return false;
            }

            var domain = trimmed[(atIndex + 1)..];
            if (domain.Contains('@', StringComparison.Ordinal))
            {
                return false;
            }

            var dotIndex = domain.AsSpan().LastIndexOf('.');
            return dotIndex > 0 && domain.Length - dotIndex - 1 >= 2;
        }
    }

    public bool ShowEmailNextStep
    {
        get
        {
            return HasValidEmailAddress || IsResendPresetSelected;
        }
    }

    public bool ShowEmailHelpLink
    {
        get
        {
            return ShowEmailNextStep && ShowEmailSecretEditor && HasEmailProviderHelpUrl;
        }
    }

    public string EmailProviderHelpLinkText
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi) switch
            {
                EmailProviderPreset.Gmail => Localization.Notifications.HelpLinkGmail,
                EmailProviderPreset.Outlook => Localization.Notifications.HelpLinkOutlook,
                EmailProviderPreset.QQMail => Localization.Notifications.HelpLinkQQ,
                EmailProviderPreset.NetEase163 => Localization.Notifications.HelpLink163,
                EmailProviderPreset.ICloud => Localization.Notifications.HelpLinkICloud,
                EmailProviderPreset.ResendApi => Localization.Notifications.HelpLinkResend,
                _ => Localization.Notifications.HelpLink,
            };
        }
    }

    public string EmailPresetServerSummary
    {
        get
        {
            var securityOptions = EmailSecurityModeOptions;
            var securityLabel = EmailSecurityModeIndex >= 0 && EmailSecurityModeIndex < securityOptions.Count
                ? securityOptions[EmailSecurityModeIndex]
                : "";
            return string.IsNullOrWhiteSpace(securityLabel)
                ? $"{EmailSmtpHost}:{EmailSmtpPort}"
                : $"{EmailSmtpHost}:{EmailSmtpPort} · {securityLabel}";
        }
    }

    public string EmailDetectionSummary
    {
        get
        {
            if (!ShowEmailNextStep)
            {
                return Localization.Notifications.DetectEmptyHint;
            }

            var preset = (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi);
            if (preset == EmailProviderPreset.ResendApi)
            {
                return Localization.Notifications.DetectResendHint;
            }

            if (preset == EmailProviderPreset.CustomSmtp)
            {
                return Localization.Notifications.DetectCustomHint;
            }

            var presetOptions = EmailProviderPresetOptions;
            var providerLabel = EmailProviderPresetIndex >= 0 && EmailProviderPresetIndex < presetOptions.Count
                ? presetOptions[EmailProviderPresetIndex]
                : preset.ToString();
            return Localization.Notifications.DetectedFormat(providerLabel, EmailPresetServerSummary);
        }
    }

    public string EmailSecretLabel
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi) switch
            {
                EmailProviderPreset.ResendApi => Localization.Notifications.SecretResend,
                EmailProviderPreset.CustomSmtp => Localization.Notifications.SecretCustomSmtp,
                EmailProviderPreset.QQMail or EmailProviderPreset.NetEase163 => Localization.Notifications.SecretAuthCode,
                _ => Localization.Notifications.SecretAppPassword,
            };
        }
    }

    public string EmailSecretPlaceholder
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi) switch
            {
                EmailProviderPreset.ResendApi => Localization.Notifications.PlaceholderResend,
                EmailProviderPreset.CustomSmtp => Localization.Notifications.PlaceholderCustomSmtp,
                EmailProviderPreset.QQMail or EmailProviderPreset.NetEase163 => Localization.Notifications.PlaceholderAuthCode,
                _ => Localization.Notifications.PlaceholderAppPassword,
            };
        }
    }

    public string EmailProviderHelpHint
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi) switch
            {
                EmailProviderPreset.Gmail => Localization.Notifications.HelpHintGmail,
                EmailProviderPreset.Outlook => Localization.Notifications.HelpHintOutlook,
                EmailProviderPreset.QQMail => Localization.Notifications.HelpHintQQ,
                EmailProviderPreset.NetEase163 => Localization.Notifications.HelpHint163,
                EmailProviderPreset.ICloud => Localization.Notifications.HelpHintICloud,
                EmailProviderPreset.ResendApi => Localization.Notifications.HelpHintResend,
                _ => Localization.Notifications.HelpHintCustomSmtp,
            };
        }
    }

    public string? EmailProviderHelpUrl
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi) switch
            {
                EmailProviderPreset.Gmail => "https://support.google.com/accounts/answer/185833",
                EmailProviderPreset.Outlook =>
                    "https://support.microsoft.com/account-billing/how-to-get-and-use-app-passwords-5896ed9b-4263-e681-128a-a6f2979a794c",
                EmailProviderPreset.QQMail => "https://service.mail.qq.com/detail/0/75",
                EmailProviderPreset.NetEase163 => "https://help.mail.163.com/",
                EmailProviderPreset.ICloud => "https://support.apple.com/en-us/HT204397",
                EmailProviderPreset.ResendApi => "https://resend.com/api-keys",
                _ => null,
            };
        }
    }

    public bool HasEmailProviderHelpUrl
    {
        get
        {
            return !string.IsNullOrWhiteSpace(EmailProviderHelpUrl);
        }
    }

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

    partial void OnNotificationsEnabledChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotificationPrivacyLevelIndexChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotifyActionRequiredChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotifyTaskFailedChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotifyTaskCompletedChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotifyOperationalBlockerChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotifyInformationalChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnSuppressNotificationsWhenFocusedChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotificationGracePeriodSecondsChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnNotificationCoalesceWindowSecondsChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursEnabledChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursStartHourChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursStartMinuteChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursEndHourChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursEndMinuteChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnQuietHoursRollIntoDigestChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnDigestFrequencyIndexChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnDigestWeeklyDayIndexChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnDigestLocalHourChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnDigestLocalMinuteChanged(int value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnDigestSkipWhenEmptyChanged(bool value)
    {
        QueueRuleSettingsSave();
    }

    partial void OnEmailFromAddressChanged(string value)
    {
        if (_applyingNotificationState)
        {
            return;
        }

        var currentPreset = (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi);
        if (currentPreset == EmailProviderPreset.ResendApi)
        {
            return;
        }

        if (currentPreset == EmailProviderPreset.CustomSmtp && !string.IsNullOrWhiteSpace(EmailSmtpHost))
        {
            return;
        }

        var atIndex = value.IndexOf('@', StringComparison.Ordinal);
        if (atIndex < 0 || atIndex == value.Length - 1)
        {
            return;
        }

        var domain = value[(atIndex + 1)..].Trim().ToLowerInvariant();
        var dotIndex = domain.LastIndexOf('.');
        if (dotIndex <= 0 || domain.Length - dotIndex - 1 < 2)
        {
            return;
        }

        var detected = domain switch
        {
            "gmail.com" or "googlemail.com" => EmailProviderPreset.Gmail,
            "qq.com" or "foxmail.com" => EmailProviderPreset.QQMail,
            "163.com" => EmailProviderPreset.NetEase163,
            "outlook.com" or "hotmail.com" or "live.com" or "msn.com" => EmailProviderPreset.Outlook,
            "icloud.com" or "me.com" or "mac.com" => EmailProviderPreset.ICloud,
            _ => EmailProviderPreset.CustomSmtp,
        };
        if ((int)detected != EmailProviderPresetIndex)
        {
            EmailProviderPresetIndex = (int)detected;
        }
    }

    partial void OnEmailProviderPresetIndexChanged(int value)
    {
        if (_applyingNotificationState)
        {
            return;
        }

        var preset = (EmailProviderPreset)Math.Clamp(value, 0, (int)EmailProviderPreset.ResendApi);
        var (host, port, security) = EmailNotificationSettings.GetPresetDefaults(preset);
        EmailSmtpHost = host;
        EmailSmtpPort = port;
        EmailSecurityModeIndex = (int)security;
        IsEmailAdvancedExpanded = preset == EmailProviderPreset.CustomSmtp;
    }

    [RelayCommand]
    private void ToggleEmailAdvanced()
    {
        IsEmailAdvancedExpanded = !IsEmailAdvancedExpanded;
    }

    [RelayCommand]
    private void ToggleRevealEmailSecret()
    {
        RevealEmailSecret = !RevealEmailSecret;
    }

    [RelayCommand]
    private void BeginAddEmailAccount()
    {
        if (_notifications is not null)
        {
            ApplyNotificationState(_notifications.State);
        }

        EmailSecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = false;
        NotificationFlyoutError = null;
        NotificationError = null;
        IsEmailEditorOpen = true;
    }

    [RelayCommand]
    private void BeginEditEmailAccount()
    {
        if (_notifications is not null)
        {
            ApplyNotificationState(_notifications.State);
        }

        EmailSecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = false;
        NotificationFlyoutError = null;
        NotificationError = null;
        IsEmailEditorOpen = true;
    }

    [RelayCommand]
    private void CancelEditEmailAccount()
    {
        if (_notifications is not null)
        {
            ApplyNotificationState(_notifications.State);
        }

        EmailSecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = false;
        NotificationFlyoutError = null;
        IsEmailEditorOpen = false;
    }

    [RelayCommand]
    private void BeginReplaceEmailSecret()
    {
        EmailSecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = true;
    }

    [RelayCommand]
    private void CancelReplaceEmailSecret()
    {
        EmailSecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = false;
    }

    private void InitializeNotifications()
    {
        RefreshNotificationLocalization();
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

            if (Equals(args.State.Settings, _lastAppliedNotificationSettings))
            {
                ApplyNotificationDeliveryStatus(args.State);
                return;
            }

            if (IsEmailEditorOpen)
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
            EmailNotificationsEnabled = email.Enabled;
            EmailProviderPresetIndex = (int)email.Preset;
            EmailSmtpHost = email.SmtpHost;
            EmailSmtpPort = email.SmtpPort;
            EmailSecurityModeIndex = (int)email.SecurityMode;
            EmailUsername = email.Username;
            EmailFromAddress = email.FromAddress;
            EmailFromDisplayName = email.FromDisplayName;
            EmailSendToSelf = email.SendToSelf;
            EmailToAddress = email.ToAddress;
            EmailResendEndpoint = email.ResendApiEndpoint;
            IsEmailAdvancedExpanded = email.Preset == EmailProviderPreset.CustomSmtp;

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
        var email = state.Settings.EffectiveEmail;
        HasStoredEmailSecret = state.HasStoredCredential;
        HasConfiguredEmailAccount = !string.IsNullOrWhiteSpace(email.EffectiveFromAddress);
        SavedEmailAddressDisplay = email.EffectiveFromAddress;
        SavedEmailSummaryDisplay = BuildSavedEmailSummary(email);
        IsEmailAccountConnected = HasConfiguredEmailAccount
            && (email.SecurityMode == EmailSmtpSecurityMode.None || state.HasStoredCredential)
            && state.LastEmailDelivery?.Succeeded != false;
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

    private string BuildSavedEmailSummary(EmailNotificationSettings email)
    {
        var presetIndex = (int)email.Preset;
        var presetOptions = EmailProviderPresetOptions;
        var presetLabel = presetIndex >= 0 && presetIndex < presetOptions.Count
            ? presetOptions[presetIndex]
            : email.Preset.ToString();
        var baseSummary = email.Preset == EmailProviderPreset.ResendApi
            ? presetLabel
            : $"{presetLabel} · {email.SmtpHost}:{email.SmtpPort}";
        if (!email.SendToSelf
            && !string.IsNullOrWhiteSpace(email.EffectiveToAddress)
            && !string.Equals(email.EffectiveToAddress, email.EffectiveFromAddress, StringComparison.OrdinalIgnoreCase))
        {
            return $"{baseSummary} → {email.EffectiveToAddress}";
        }

        return baseSummary;
    }

    private NotificationSettings BuildDraftNotificationSettings(bool? enableEmailOverride = null, bool? enableGlobalOverride = null)
    {
        var existing = _notifications?.State.Settings;
        var sendToSelf = IsResendPresetSelected ? string.IsNullOrWhiteSpace(EmailToAddress) : EmailSendToSelf;
        var email = new EmailNotificationSettings(
            enableEmailOverride ?? EmailNotificationsEnabled,
            (EmailProviderPreset)Math.Clamp(EmailProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi),
            EmailSmtpHost,
            EmailSmtpPort,
            (EmailSmtpSecurityMode)Math.Clamp(EmailSecurityModeIndex, 0, (int)EmailSmtpSecurityMode.None),
            EmailUsername,
            EmailFromAddress,
            EmailFromDisplayName,
            sendToSelf,
            EmailToAddress,
            existing?.EffectiveEmail.CredentialId,
            EmailResendEndpoint);

        return BuildRuleSettings(existing, email, enableGlobalOverride);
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
    private async Task ConnectEmailAccountAsync()
    {
        if (_notifications is null || IsNotificationBusy)
        {
            return;
        }

        IsNotificationBusy = true;
        NotificationFlyoutError = null;
        NotificationError = null;
        NotificationStatus = null;
        try
        {
            var hasEmail = !string.IsNullOrWhiteSpace(EmailFromAddress);
            var enableEmail = hasEmail;
            var enableGlobal = (!HasConfiguredEmailAccount && hasEmail) || NotificationsEnabled;
            var draft = BuildDraftNotificationSettings(enableEmailOverride: enableEmail, enableGlobalOverride: enableGlobal);
            var secret = ShowEmailSecretEditor && !string.IsNullOrEmpty(EmailSecretInput) ? EmailSecretInput : null;
            var state = await _notifications.UpdateSettingsAsync(draft, secret, clearSecret: false).ConfigureAwait(true);
            EmailSecretInput = "";
            RevealEmailSecret = false;
            IsReplacingEmailSecret = false;
            ApplyNotificationState(state);
            if (string.IsNullOrWhiteSpace(state.Error))
            {
                IsEmailEditorOpen = false;
                NotificationStatus = null;
            }
            else
            {
                NotificationFlyoutError = state.Error;
            }
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveEmailAccountAsync()
    {
        if (_notifications is null || IsNotificationBusy)
        {
            return;
        }

        IsNotificationBusy = true;
        NotificationFlyoutError = null;
        NotificationError = null;
        NotificationStatus = null;
        try
        {
            var existing = _notifications.State.Settings;
            var clearedEmail = new EmailNotificationSettings(
                Enabled: false,
                Preset: EmailProviderPreset.Gmail,
                SmtpHost: "smtp.gmail.com",
                SmtpPort: 587,
                SecurityMode: EmailSmtpSecurityMode.StartTls);
            var updated = existing with { Email = clearedEmail, };
            var state = await _notifications.UpdateSettingsAsync(updated, null, clearSecret: true).ConfigureAwait(true);
            EmailSecretInput = "";
            RevealEmailSecret = false;
            IsReplacingEmailSecret = false;
            IsEmailEditorOpen = false;
            ApplyNotificationState(state);
            if (!string.IsNullOrWhiteSpace(state.Error))
            {
                NotificationError = state.Error;
            }
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    [RelayCommand]
    private async Task ClearNotificationSecretAsync()
    {
        if (_notifications is null || IsNotificationBusy || !HasStoredEmailSecret)
        {
            return;
        }

        IsNotificationBusy = true;
        NotificationError = null;
        NotificationStatus = null;
        try
        {
            var draft = BuildDraftNotificationSettings();
            var state = await _notifications.UpdateSettingsAsync(draft, null, clearSecret: true).ConfigureAwait(true);
            EmailSecretInput = "";
            RevealEmailSecret = false;
            ApplyNotificationState(state);
            NotificationStatus = "Stored email credential cleared.";
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    [RelayCommand]
    private async Task SendTestEmailAsync()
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
            NotificationTestResult result;
            if (!IsEmailEditorOpen)
            {
                result = await _notifications.SendTestEmailAsync().ConfigureAwait(true);
            }
            else
            {
                var draft = BuildDraftNotificationSettings(enableEmailOverride: true);
                var secret = ShowEmailSecretEditor && !string.IsNullOrEmpty(EmailSecretInput) ? EmailSecretInput : null;
                result = await _notifications.SendTestEmailAsync(draft, secret).ConfigureAwait(true);
            }

            if (result.Succeeded)
            {
                NotificationError = null;
                NotificationStatus = result.Message;
            }
            else
            {
                NotificationStatus = null;
                NotificationError = result.Message;
            }
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    [RelayCommand]
    private async Task SendDigestNowAsync()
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
            var result = await _notifications.SendDigestNowAsync().ConfigureAwait(true);
            if (result.Succeeded)
            {
                NotificationError = null;
                NotificationStatus = result.Message;
            }
            else
            {
                NotificationStatus = null;
                NotificationError = result.Message;
            }
        }
        finally
        {
            IsNotificationBusy = false;
        }
    }

    internal void RefreshNotificationLocalization()
    {
        NotificationPrivacyOptions = BuildPrivacyOptions();
        EmailProviderPresetOptions = BuildPresetOptions();
        EmailSecurityModeOptions = BuildSecurityOptions();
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

        OnPropertyChanged(nameof(ShowEmailNextStep));
        OnPropertyChanged(nameof(ShowSavedEmailSecretChip));
        OnPropertyChanged(nameof(ShowEmailSecretEditor));
        OnPropertyChanged(nameof(ShowCancelReplaceEmailSecret));
        OnPropertyChanged(nameof(ShowEmailHelpLink));
        OnPropertyChanged(nameof(EmailEditorTitle));
        OnPropertyChanged(nameof(EmailConnectButtonText));
        OnPropertyChanged(nameof(EmailPresetServerSummary));
        OnPropertyChanged(nameof(EmailDetectionSummary));
        OnPropertyChanged(nameof(EmailSecretLabel));
        OnPropertyChanged(nameof(EmailSecretPlaceholder));
        OnPropertyChanged(nameof(EmailProviderHelpHint));
        OnPropertyChanged(nameof(EmailProviderHelpLinkText));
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

    private static IReadOnlyList<string> BuildPresetOptions()
    {
        return
        [
            Localization.Notifications.PresetGmail,
            Localization.Notifications.PresetOutlook,
            Localization.Notifications.PresetQQ,
            Localization.Notifications.Preset163,
            Localization.Notifications.PresetICloud,
            Localization.Notifications.PresetCustom,
            Localization.Notifications.PresetResend,
        ];
    }

    private static IReadOnlyList<string> BuildSecurityOptions()
    {
        return
        [
            Localization.Notifications.SecurityAuto,
            Localization.Notifications.SecurityStartTls,
            Localization.Notifications.SecuritySsl,
            Localization.Notifications.SecurityNone,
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