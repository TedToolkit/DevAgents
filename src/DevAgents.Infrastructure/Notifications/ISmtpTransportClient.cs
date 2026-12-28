// -----------------------------------------------------------------------
// <copyright file="ISmtpTransportClient.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using MimeKit;

namespace DevAgents.Infrastructure.Notifications;

internal interface ISmtpTransportClient
{
    Task SendAsync(
        string host,
        int port,
        EmailSmtpSecurityMode securityMode,
        string? username,
        string? password,
        MimeMessage message,
        CancellationToken cancellationToken);
}