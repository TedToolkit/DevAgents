// -----------------------------------------------------------------------
// <copyright file="EmailNotificationSettings.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Bring-Your-Own (BYO) email transport and addressing configuration.</summary>
public sealed record EmailNotificationSettings(
    bool Enabled = false,
    EmailProviderPreset Preset = EmailProviderPreset.Gmail,
    string SmtpHost = "smtp.gmail.com",
    int SmtpPort = 587,
    EmailSmtpSecurityMode SecurityMode = EmailSmtpSecurityMode.StartTls,
    string Username = "",
    string FromAddress = "",
    string FromDisplayName = "DevAgents",
    bool SendToSelf = true,
    string ToAddress = "",
    Guid? CredentialId = null,
    string ResendApiEndpoint = "https://api.resend.com/emails")
{
    [JsonIgnore]
    public string EffectiveFromAddress
    {
        get
        {
            return string.IsNullOrWhiteSpace(FromAddress) ? Username.Trim() : FromAddress.Trim();
        }
    }

    [JsonIgnore]
    public string EffectiveToAddress
    {
        get
        {
            return SendToSelf || string.IsNullOrWhiteSpace(ToAddress)
                ? EffectiveFromAddress
                : ToAddress.Trim();
        }
    }

    public static (string Host, int Port, EmailSmtpSecurityMode SecurityMode) GetPresetDefaults(EmailProviderPreset preset)
    {
        return preset switch
        {
            EmailProviderPreset.Gmail => ("smtp.gmail.com", 587, EmailSmtpSecurityMode.StartTls),
            EmailProviderPreset.Outlook => ("smtp.office365.com", 587, EmailSmtpSecurityMode.StartTls),
            EmailProviderPreset.QQMail => ("smtp.qq.com", 465, EmailSmtpSecurityMode.SslOnConnect),
            EmailProviderPreset.NetEase163 => ("smtp.163.com", 465, EmailSmtpSecurityMode.SslOnConnect),
            EmailProviderPreset.ICloud => ("smtp.mail.me.com", 587, EmailSmtpSecurityMode.StartTls),
            EmailProviderPreset.CustomSmtp => ("", 587, EmailSmtpSecurityMode.Auto),
            EmailProviderPreset.ResendApi => ("", 443, EmailSmtpSecurityMode.SslOnConnect),
            _ => ("", 587, EmailSmtpSecurityMode.Auto),
        };
    }
}