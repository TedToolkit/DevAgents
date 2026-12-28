// -----------------------------------------------------------------------
// <copyright file="EmailAccountViewModel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.ViewModels;

internal sealed partial class EmailAccountViewModel : ObservableObject
{
    private bool _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSmtpPresetSelected))]
    [NotifyPropertyChangedFor(nameof(IsResendPresetSelected))]
    [NotifyPropertyChangedFor(nameof(ShowEmailNextStep))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    [NotifyPropertyChangedFor(nameof(PresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(DetectionSummary))]
    [NotifyPropertyChangedFor(nameof(ShowRecipientOnMainCard))]
    [NotifyPropertyChangedFor(nameof(ShowRecipientInAdvanced))]
    [NotifyPropertyChangedFor(nameof(SecretLabel))]
    [NotifyPropertyChangedFor(nameof(SecretPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ProviderHelpHint))]
    [NotifyPropertyChangedFor(nameof(ProviderHelpLinkText))]
    [NotifyPropertyChangedFor(nameof(ProviderHelpUrl))]
    [NotifyPropertyChangedFor(nameof(HasEmailProviderHelpUrl))]
    public partial int ProviderPresetIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(DetectionSummary))]
    public partial string SmtpHost { get; set; } = "smtp.gmail.com";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(DetectionSummary))]
    public partial int SmtpPort { get; set; } = 587;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PresetServerSummary))]
    [NotifyPropertyChangedFor(nameof(DetectionSummary))]
    public partial int SecurityModeIndex { get; set; } = (int)EmailSmtpSecurityMode.StartTls;

    [ObservableProperty]
    public partial string Username { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidEmailAddress))]
    [NotifyPropertyChangedFor(nameof(ShowEmailNextStep))]
    [NotifyPropertyChangedFor(nameof(ShowEmailHelpLink))]
    [NotifyPropertyChangedFor(nameof(DetectionSummary))]
    public partial string FromAddress { get; set; } = "";

    [ObservableProperty]
    public partial string FromDisplayName { get; set; } = "DevAgents";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRecipientInAdvanced))]
    public partial bool SendToSelf { get; set; } = true;

    [ObservableProperty]
    public partial bool IsEmailAdvancedExpanded { get; set; }

    [ObservableProperty]
    public partial string ToAddress { get; set; } = "";

    [ObservableProperty]
    public partial string SecretInput { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecretPasswordChar))]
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
    [NotifyPropertyChangedFor(nameof(EditorTitle))]
    [NotifyPropertyChangedFor(nameof(ConnectButtonText))]
    public partial bool HasConfiguredEmailAccount { get; set; }

    [ObservableProperty]
    public partial string SavedEmailAddressDisplay { get; set; } = "";

    [ObservableProperty]
    public partial string SavedEmailSummaryDisplay { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmailAccountConnected { get; set; }

    [ObservableProperty]
    public partial string ResendEndpoint { get; set; } = "https://api.resend.com/emails";

    [ObservableProperty]
    public partial IReadOnlyList<string> ProviderPresetOptions { get; set; } = BuildPresetOptions();

    [ObservableProperty]
    public partial IReadOnlyList<string> SecurityModeOptions { get; set; } = BuildSecurityOptions();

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

    public string EditorTitle
    {
        get
        {
            return HasConfiguredEmailAccount
                ? Localization.Notifications.EditEmailTitle
                : Localization.Notifications.AddEmail;
        }
    }

    public string ConnectButtonText
    {
        get
        {
            return HasConfiguredEmailAccount
                ? Localization.Notifications.UpdateEmail
                : Localization.Common.Connect;
        }
    }

    public char SecretPasswordChar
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
            return ProviderPresetIndex != (int)EmailProviderPreset.ResendApi;
        }
    }

    public bool IsResendPresetSelected
    {
        get
        {
            return ProviderPresetIndex == (int)EmailProviderPreset.ResendApi;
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
            return !IsResendPresetSelected && !SendToSelf;
        }
    }

    public bool HasValidEmailAddress
    {
        get
        {
            return TryExtractEmailDomain(FromAddress, out _);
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

    public string ProviderHelpLinkText
    {
        get
        {
            return CurrentEmailPreset switch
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

    public string PresetServerSummary
    {
        get
        {
            var securityOptions = SecurityModeOptions;
            var securityLabel = SecurityModeIndex >= 0 && SecurityModeIndex < securityOptions.Count
                ? securityOptions[SecurityModeIndex]
                : "";
            return string.IsNullOrWhiteSpace(securityLabel)
                ? $"{SmtpHost}:{SmtpPort}"
                : $"{SmtpHost}:{SmtpPort} · {securityLabel}";
        }
    }

    public string DetectionSummary
    {
        get
        {
            if (!ShowEmailNextStep)
            {
                return Localization.Notifications.DetectEmptyHint;
            }

            var preset = CurrentEmailPreset;
            if (preset == EmailProviderPreset.ResendApi)
            {
                return Localization.Notifications.DetectResendHint;
            }

            if (preset == EmailProviderPreset.CustomSmtp)
            {
                return Localization.Notifications.DetectCustomHint;
            }

            var presetOptions = ProviderPresetOptions;
            var providerLabel = ProviderPresetIndex >= 0 && ProviderPresetIndex < presetOptions.Count
                ? presetOptions[ProviderPresetIndex]
                : preset.ToString();
            return Localization.Notifications.DetectedFormat(providerLabel, PresetServerSummary);
        }
    }

    public string SecretLabel
    {
        get
        {
            return CurrentEmailPreset switch
            {
                EmailProviderPreset.ResendApi => Localization.Notifications.SecretResend,
                EmailProviderPreset.CustomSmtp => Localization.Notifications.SecretCustomSmtp,
                EmailProviderPreset.QQMail or EmailProviderPreset.NetEase163 => Localization.Notifications.SecretAuthCode,
                _ => Localization.Notifications.SecretAppPassword,
            };
        }
    }

    public string SecretPlaceholder
    {
        get
        {
            return CurrentEmailPreset switch
            {
                EmailProviderPreset.ResendApi => Localization.Notifications.PlaceholderResend,
                EmailProviderPreset.CustomSmtp => Localization.Notifications.PlaceholderCustomSmtp,
                EmailProviderPreset.QQMail or EmailProviderPreset.NetEase163 => Localization.Notifications.PlaceholderAuthCode,
                _ => Localization.Notifications.PlaceholderAppPassword,
            };
        }
    }

    public string ProviderHelpHint
    {
        get
        {
            return CurrentEmailPreset switch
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

    public string? ProviderHelpUrl
    {
        get
        {
            return CurrentEmailPreset switch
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

    private EmailProviderPreset CurrentEmailPreset
    {
        get
        {
            return (EmailProviderPreset)Math.Clamp(ProviderPresetIndex, 0, (int)EmailProviderPreset.ResendApi);
        }
    }

    public bool HasEmailProviderHelpUrl
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ProviderHelpUrl);
        }
    }

    internal string? DraftSecret
    {
        get
        {
            return ShowEmailSecretEditor && !string.IsNullOrEmpty(SecretInput) ? SecretInput : null;
        }
    }

    internal void Load(EmailNotificationSettings email)
    {
        _loading = true;
        try
        {
            ProviderPresetIndex = (int)email.Preset;
            SmtpHost = email.SmtpHost;
            SmtpPort = email.SmtpPort;
            SecurityModeIndex = (int)email.SecurityMode;
            Username = email.Username;
            FromAddress = email.FromAddress;
            FromDisplayName = email.FromDisplayName;
            SendToSelf = email.SendToSelf;
            ToAddress = email.ToAddress;
            ResendEndpoint = email.ResendApiEndpoint;
            IsEmailAdvancedExpanded = email.Preset == EmailProviderPreset.CustomSmtp;
        }
        finally
        {
            _loading = false;
        }
    }

    internal void ApplyDeliveryStatus(NotificationSettingsState state)
    {
        var email = state.Settings.EffectiveEmail;
        HasStoredEmailSecret = state.HasStoredCredential;
        HasConfiguredEmailAccount = !string.IsNullOrWhiteSpace(email.EffectiveFromAddress);
        SavedEmailAddressDisplay = email.EffectiveFromAddress;
        SavedEmailSummaryDisplay = BuildSavedEmailSummary(email);
        IsEmailAccountConnected = HasConfiguredEmailAccount
            && (email.SecurityMode == EmailSmtpSecurityMode.None || state.HasStoredCredential)
            && state.LastEmailDelivery?.Succeeded != false;
    }

    internal EmailNotificationSettings BuildDraft(EmailNotificationSettings existing, bool enabled)
    {
        var sendToSelf = IsResendPresetSelected ? string.IsNullOrWhiteSpace(ToAddress) : SendToSelf;
        return new(
            enabled,
            CurrentEmailPreset,
            SmtpHost,
            SmtpPort,
            (EmailSmtpSecurityMode)Math.Clamp(SecurityModeIndex, 0, (int)EmailSmtpSecurityMode.None),
            Username,
            FromAddress,
            FromDisplayName,
            sendToSelf,
            ToAddress,
            existing.CredentialId,
            ResendEndpoint);
    }

    internal void RefreshLocalization()
    {
        ProviderPresetOptions = BuildPresetOptions();
        SecurityModeOptions = BuildSecurityOptions();
        OnPropertyChanged(nameof(ShowEmailNextStep));
        OnPropertyChanged(nameof(ShowSavedEmailSecretChip));
        OnPropertyChanged(nameof(ShowEmailSecretEditor));
        OnPropertyChanged(nameof(ShowCancelReplaceEmailSecret));
        OnPropertyChanged(nameof(ShowEmailHelpLink));
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(ConnectButtonText));
        OnPropertyChanged(nameof(PresetServerSummary));
        OnPropertyChanged(nameof(DetectionSummary));
        OnPropertyChanged(nameof(SecretLabel));
        OnPropertyChanged(nameof(SecretPlaceholder));
        OnPropertyChanged(nameof(ProviderHelpHint));
        OnPropertyChanged(nameof(ProviderHelpLinkText));
    }

    partial void OnFromAddressChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        var currentPreset = CurrentEmailPreset;
        if (currentPreset == EmailProviderPreset.ResendApi
            || (currentPreset == EmailProviderPreset.CustomSmtp && !string.IsNullOrWhiteSpace(SmtpHost))
            || !TryExtractEmailDomain(value, out var domain))
        {
            return;
        }

        var detected = domain.ToLowerInvariant() switch
        {
            "gmail.com" or "googlemail.com" => EmailProviderPreset.Gmail,
            "qq.com" or "foxmail.com" => EmailProviderPreset.QQMail,
            "163.com" => EmailProviderPreset.NetEase163,
            "outlook.com" or "hotmail.com" or "live.com" or "msn.com" => EmailProviderPreset.Outlook,
            "icloud.com" or "me.com" or "mac.com" => EmailProviderPreset.ICloud,
            _ => EmailProviderPreset.CustomSmtp,
        };
        if ((int)detected != ProviderPresetIndex)
        {
            ProviderPresetIndex = (int)detected;
        }
    }

    partial void OnProviderPresetIndexChanged(int value)
    {
        if (_loading)
        {
            return;
        }

        var preset = (EmailProviderPreset)Math.Clamp(value, 0, (int)EmailProviderPreset.ResendApi);
        var (host, port, security) = EmailNotificationSettings.GetPresetDefaults(preset);
        SmtpHost = host;
        SmtpPort = port;
        SecurityModeIndex = (int)security;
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
    private void BeginReplaceEmailSecret()
    {
        ResetEmailSecretEditor(replacing: true);
    }

    [RelayCommand]
    private void CancelReplaceEmailSecret()
    {
        ResetEmailSecretEditor();
    }

    private static bool TryExtractEmailDomain(string address, out string domain)
    {
        domain = "";
        var trimmed = address.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var atIndex = trimmed.IndexOf('@', StringComparison.Ordinal);
        if (atIndex <= 0 || atIndex == trimmed.Length - 1)
        {
            return false;
        }

        var candidate = trimmed[(atIndex + 1)..];
        if (candidate.Contains('@', StringComparison.Ordinal))
        {
            return false;
        }

        var dotIndex = candidate.AsSpan().LastIndexOf('.');
        if (dotIndex <= 0 || candidate.Length - dotIndex - 1 < 2)
        {
            return false;
        }

        domain = candidate;
        return true;
    }

    internal void ResetEmailSecretEditor(bool replacing = false)
    {
        SecretInput = "";
        RevealEmailSecret = false;
        IsReplacingEmailSecret = replacing;
    }

    private string BuildSavedEmailSummary(EmailNotificationSettings email)
    {
        var presetIndex = (int)email.Preset;
        var presetOptions = ProviderPresetOptions;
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
}