// -----------------------------------------------------------------------
// <copyright file="EmailProviderPreset.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Dtos;

/// <summary>Identifies a built-in email transport preset.</summary>
public enum EmailProviderPreset
{
    Gmail = 0,

    Outlook = 1,

    QQMail = 2,

    NetEase163 = 3,

    ICloud = 4,

    CustomSmtp = 5,

    ResendApi = 6,
}