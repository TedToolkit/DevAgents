// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupSection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record RuntimeUsagePopupSection(
    RuntimeKind Runtime,
    string Title,
    string? AccountSubtitle,
    IReadOnlyList<RuntimeUsagePopupGroup> Groups,
    string? EmptyMessage,
    UsageIndicatorState IndicatorState = UsageIndicatorState.Normal,
    string? StatusBadge = null,
    RuntimeUsagePopupCredits? Credits = null,
    Guid? ProfileId = null,
    bool CanReconnect = false)
{
    public bool HasAccountSubtitle
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AccountSubtitle);
        }
    }

    public bool HasStatusBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(StatusBadge);
        }
    }

    public bool HasCredits
    {
        get
        {
            return Credits is not null;
        }
    }

    public bool IsUsingCredits
    {
        get
        {
            return IndicatorState == UsageIndicatorState.UsingCredits;
        }
    }

    public bool IsExhausted
    {
        get
        {
            return IndicatorState == UsageIndicatorState.Exhausted;
        }
    }

    public bool IsUnavailable
    {
        get
        {
            return IndicatorState == UsageIndicatorState.Unavailable;
        }
    }

    public bool ShowOpenSettingsAction
    {
        get
        {
            return IsUnavailable && !CanReconnect;
        }
    }

    public bool HasGroups
    {
        get
        {
            return Groups.Count > 0;
        }
    }

    public bool HasEmptyMessage
    {
        get
        {
            return !HasGroups && !string.IsNullOrWhiteSpace(EmptyMessage);
        }
    }
}