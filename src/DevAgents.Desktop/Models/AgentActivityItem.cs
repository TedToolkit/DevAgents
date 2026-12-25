// -----------------------------------------------------------------------
// <copyright file="AgentActivityItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Avalonia.Media.Imaging;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record AgentActivityItem(
    AgentActivityMessage Message,
    string ProjectName,
    string ObjectReference,
    string AgentRoleLabel,
    string Summary,
    string TimestampLabel,
    string TickerText,
    string TooltipText,
    string AttentionBadgeLabel,
    MaterialIconKind StatusIcon,
    Bitmap? ProjectAvatar,
    bool CanNavigate)
{
    public bool HasObjectReference
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ObjectReference);
        }
    }

    public bool IsActionRequired
    {
        get
        {
            return Message.Attention == AgentActivityAttention.ActionRequired;
        }
    }

    public bool IsResolved
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Resolved;
        }
    }

    public bool IsSuperseded
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Superseded;
        }
    }

    public bool IsInformational
    {
        get
        {
            return Message.Attention == AgentActivityAttention.Informational;
        }
    }

    public bool IsUnread
    {
        get
        {
            return !Message.IsRead;
        }
    }

    public bool IsSample
    {
        get
        {
            return Message.IsSample;
        }
    }

    public bool HasAttentionBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(AttentionBadgeLabel);
        }
    }
}