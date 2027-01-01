// -----------------------------------------------------------------------
// <copyright file="ConnectedAiItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    bool AllowCreditsOverage = false,
    RuntimeBillingMode BillingMode = RuntimeBillingMode.SubscriptionManaged)
{
    public bool IsUserManaged
    {
        get
        {
            return BillingMode == RuntimeBillingMode.UserManaged;
        }
    }

    public bool ShowCreditsOverage
    {
        get
        {
            return !IsUserManaged;
        }
    }

    public bool CanEdit
    {
        get
        {
            return Runtime == RuntimeKind.Acp;
        }
    }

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