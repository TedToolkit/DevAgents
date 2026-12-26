// -----------------------------------------------------------------------
// <copyright file="ActiveChatSessionItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ActiveChatSessionItem(
    ChatContext Context,
    string ScopeTitle,
    string ProjectLabel,
    string StatusLabel,
    string TimestampLabel,
    string PreviewText,
    MaterialIconKind Icon,
    bool HasPendingDecision,
    bool IsLiveBusy,
    bool HasUnreadReply,
    AggregateChatScope? AggregateScope = null)
{
    public bool HasPreview
    {
        get
        {
            return !string.IsNullOrWhiteSpace(PreviewText);
        }
    }

    public bool ShowUnreadOnly
    {
        get
        {
            return HasUnreadReply && !HasPendingDecision;
        }
    }

    public bool ShowDefaultStatus
    {
        get
        {
            return !HasUnreadReply && !HasPendingDecision;
        }
    }
}