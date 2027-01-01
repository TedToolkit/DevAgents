// -----------------------------------------------------------------------
// <copyright file="RuntimeUsagePopupSection.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    bool CanReconnect = false,
    bool IsPreferred = false,
    bool IsHighlighted = false)
{
    public bool HasSameContent(RuntimeUsagePopupSection other)
    {
        // Record equality compares the nested lists by reference. Compare their rendered values instead.
        if (Groups.Count != other.Groups.Count || this with { Groups = other.Groups, } != other)
        {
            return false;
        }

        for (var index = 0; index < Groups.Count; index++)
        {
            var group = Groups[index];
            var next = other.Groups[index];
            if (group with { Rows = next.Rows, } != next || !group.Rows.SequenceEqual(next.Rows))
            {
                return false;
            }
        }

        return true;
    }

    public bool ShowPreference
    {
        get
        {
            return IsPreferred || !IsUnavailable;
        }
    }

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