// -----------------------------------------------------------------------
// <copyright file="ConnectedAiItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record ConnectedAiItem(
    Guid ProfileId,
    RuntimeKind Runtime,
    string DisplayName,
    string DefaultName,
    string Subtitle,
    string ConnectionLabel,
    bool IsConnected,
    bool CanReconnect,
    bool IsChecking,
    bool CanRefresh,
    string? ProviderDetail = null)
{
    public string StatusLabel
    {
        get
        {
            return IsConnected ? Localization.Common.Connected : ConnectionLabel;
        }
    }

    public bool HasProviderDetail
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ProviderDetail);
        }
    }
}