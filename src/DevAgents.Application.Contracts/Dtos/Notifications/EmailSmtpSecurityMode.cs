// -----------------------------------------------------------------------
// <copyright file="EmailSmtpSecurityMode.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Specifies the TLS transport security mode for SMTP connections.</summary>
public enum EmailSmtpSecurityMode
{
    Auto = 0,

    StartTls = 1,

    SslOnConnect = 2,

    None = 3,
}