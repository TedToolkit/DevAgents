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
    string Subtitle,
    string ConnectionLabel,
    bool IsConnected,
    bool IsChecking,
    bool CanRefresh,
    bool AllowCreditsOverage = false)
{
    public string StatusLabel
    {
        get
        {
            if (IsChecking)
            {
                return IsConnected ? Localization.Agents.Refreshing : Localization.Agents.Connecting;
            }

            return IsConnected ? Localization.Common.Connected : ConnectionLabel;
        }
    }
}