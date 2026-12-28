// -----------------------------------------------------------------------
// <copyright file="EmailNotificationChannel.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Notifications;

using MailKit.Net.Smtp;
using MailKit.Security;

using Microsoft.Extensions.DependencyInjection;

using MimeKit;

using TedToolkit.DependencyInjection;

namespace DevAgents.Infrastructure.Notifications;

[Singleton<INotificationChannel>(Mode = ServiceRegistrationMode.TryAddEnumerable)]
public sealed class EmailNotificationChannel : INotificationChannel, IDisposable
{
    private readonly ISmtpTransportClient _smtp;

    private readonly HttpClient _http;

    private readonly bool _ownsHttpClient;

    public EmailNotificationChannel()
        : this(new MailKitSmtpTransportClient(), new HttpClient(), true)
    {
    }

    internal EmailNotificationChannel(ISmtpTransportClient smtp, HttpClient? http = null, bool ownsHttpClient = false)
    {
        ArgumentNullException.ThrowIfNull(smtp);
        _smtp = smtp;
        _http = http ?? new();
        _ownsHttpClient = http is null || ownsHttpClient;
    }

    public NotificationChannelKind Kind
    {
        get
        {
            return NotificationChannelKind.Email;
        }
    }

    public async Task<NotificationChannelSendResult> SendAsync(
        NotificationDispatchItem item,
        NotificationSettings settings,
        string? secret,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(settings);

        var email = settings.EffectiveEmail;
        var fromAddress = email.EffectiveFromAddress;
        var toAddress = email.EffectiveToAddress;
        if (!MailboxAddress.TryParse(fromAddress, out var fromMailbox))
        {
            return new(false, "Sender email address is missing or invalid.");
        }

        if (!MailboxAddress.TryParse(toAddress, out var toMailbox))
        {
            return new(false, "Recipient email address is missing or invalid.");
        }

        if (email.Preset == EmailProviderPreset.ResendApi)
        {
            return await SendViaResendAsync(item, email, fromMailbox, toMailbox, secret, cancellationToken)
                .ConfigureAwait(false);
        }

        return await SendViaSmtpAsync(item, email, fromMailbox, toMailbox, secret, cancellationToken)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (!_ownsHttpClient)
        {
            return;
        }

        _http.Dispose();
    }

    internal static MimeMessage BuildMimeMessage(
        NotificationDispatchItem item,
        EmailNotificationSettings email,
        MailboxAddress fromMailbox,
        MailboxAddress toMailbox)
    {
        var message = new MimeMessage();
        var displayName = string.IsNullOrWhiteSpace(email.FromDisplayName) ? "DevAgents" : email.FromDisplayName.Trim();
        message.From.Add(new MailboxAddress(displayName, fromMailbox.Address));
        message.To.Add(toMailbox);
        message.Subject = item.Subject;

        if (item.ThreadHeaders is { } thread)
        {
            message.MessageId = TrimAngleBrackets(thread.MessageId);
            if (!string.IsNullOrWhiteSpace(thread.InReplyTo))
            {
                message.InReplyTo = TrimAngleBrackets(thread.InReplyTo);
            }

            foreach (var reference in thread.References)
            {
                if (!string.IsNullOrWhiteSpace(reference))
                {
                    message.References.Add(TrimAngleBrackets(reference));
                }
            }
        }

        var builder = new BodyBuilder() { TextBody = item.PlainTextBody, HtmlBody = item.HtmlBody, };
        message.Body = builder.ToMessageBody();
        return message;
    }

    private async Task<NotificationChannelSendResult> SendViaSmtpAsync(
        NotificationDispatchItem item,
        EmailNotificationSettings email,
        MailboxAddress fromMailbox,
        MailboxAddress toMailbox,
        string? secret,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email.SmtpHost))
        {
            return new(false, "SMTP host is required.");
        }

        var username = string.IsNullOrWhiteSpace(email.Username) ? fromMailbox.Address : email.Username.Trim();
        if (email.SecurityMode != EmailSmtpSecurityMode.None && string.IsNullOrEmpty(secret))
        {
            return new(false, "SMTP password or app password is not configured.");
        }

        using var message = BuildMimeMessage(item, email, fromMailbox, toMailbox);
        try
        {
            await _smtp.SendAsync(
                email.SmtpHost.Trim(),
                email.SmtpPort,
                email.SecurityMode,
                username,
                secret,
                message,
                cancellationToken).ConfigureAwait(false);
            return new(true, $"Email sent to {toMailbox.Address}.");
        }
        catch (AuthenticationException exception)
        {
            return new(false,
                "SMTP authentication failed (535). Use an App Password or SMTP authorization code rather than your account login password.",
                exception.Message,
                IsTransientFailure: false);
        }
        catch (SmtpCommandException exception)
        {
            var code = (int)exception.StatusCode;
            var isAuth = code == 535 || exception.Message.Contains("535", StringComparison.Ordinal);
            if (isAuth)
            {
                return new(false,
                    "SMTP authentication failed (535). Use an App Password or SMTP authorization code rather than your account login password.",
                    exception.Message,
                    IsTransientFailure: false);
            }

            var isTransient = code is >= 400 and < 500;
            return new(false, $"SMTP server rejected the message ({code}).", exception.Message, isTransient);
        }
        catch (SmtpProtocolException exception)
        {
            return new(false, "SMTP protocol error while sending email.", exception.Message, IsTransientFailure: true);
        }
        catch (Exception exception) when (exception is SocketException or TimeoutException or IOException)
        {
            return new(
                false,
                $"Could not reach SMTP server '{email.SmtpHost}:{email.SmtpPort}'.",
                exception.Message,
                IsTransientFailure: true);
        }
    }

    private async Task<NotificationChannelSendResult> SendViaResendAsync(
        NotificationDispatchItem item,
        EmailNotificationSettings email,
        MailboxAddress fromMailbox,
        MailboxAddress toMailbox,
        string? secret,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return new(false, "Resend API key is not configured.");
        }

        if (!Uri.TryCreate(email.ResendApiEndpoint, UriKind.Absolute, out var endpoint)
            || (!string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) && !endpoint.IsLoopback))
        {
            return new(false, "Resend API endpoint must be a valid HTTPS URL.");
        }

        var displayName = string.IsNullOrWhiteSpace(email.FromDisplayName) ? "DevAgents" : email.FromDisplayName.Trim();
        var fromFormatted = string.Format(CultureInfo.InvariantCulture, "{0} <{1}>", displayName, fromMailbox.Address);
        Dictionary<string, string>? headers = null;
        if (item.ThreadHeaders is { } thread)
        {
            headers = new(StringComparer.Ordinal) { ["Message-ID"] = thread.MessageId, };
            if (!string.IsNullOrWhiteSpace(thread.InReplyTo))
            {
                headers["In-Reply-To"] = thread.InReplyTo;
            }

            if (thread.References.Count > 0)
            {
                headers["References"] = string.Join(' ', thread.References);
            }
        }

        var payload = new ResendEmailPayload(
            fromFormatted,
            [toMailbox.Address,],
            item.Subject,
            item.PlainTextBody,
            item.HtmlBody,
            headers);
        var json = JsonSerializer.Serialize(payload, ResendEmailJsonContext.Default.ResendEmailPayload);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Content = content;
        request.Headers.Authorization = new("Bearer", secret.Trim());

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return new(true, $"Email sent to {toMailbox.Address} via Resend.");
            }

            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var isTransient = response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500;
            return new(false, $"Resend API returned HTTP {(int)response.StatusCode}.", detail, isTransient);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            return new(false, "Network error while contacting Resend API.", exception.Message, IsTransientFailure: true);
        }
    }

    private static string TrimAngleBrackets(string value)
    {
        return value.Trim().TrimStart('<').TrimEnd('>');
    }
}