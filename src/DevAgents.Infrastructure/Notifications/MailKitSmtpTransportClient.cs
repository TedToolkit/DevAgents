// -----------------------------------------------------------------------
// <copyright file="MailKitSmtpTransportClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;

using MimeKit;

namespace DevAgents.Infrastructure.Notifications;

internal sealed class MailKitSmtpTransportClient : ISmtpTransportClient
{
    public async Task SendAsync(
        string host,
        int port,
        EmailSmtpSecurityMode securityMode,
        string? username,
        string? password,
        MimeMessage message,
        CancellationToken cancellationToken)
    {
        var options = securityMode switch
        {
            EmailSmtpSecurityMode.StartTls => SecureSocketOptions.StartTls,
            EmailSmtpSecurityMode.SslOnConnect => SecureSocketOptions.SslOnConnect,
            EmailSmtpSecurityMode.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto,
        };

        var client = new SmtpClient();
        await using (client.ConfigureAwait(false))
        {
            await client.ConnectAsync(host, port, options, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrEmpty(password))
            {
                await client.AuthenticateAsync(username, password, cancellationToken).ConfigureAwait(false);
            }

            await client.SendAsync(FormatOptions.Default, new SendRequest(message), cancellationToken).ConfigureAwait(false);
            await client.DisconnectAsync(true, cancellationToken).ConfigureAwait(false);
        }
    }
}