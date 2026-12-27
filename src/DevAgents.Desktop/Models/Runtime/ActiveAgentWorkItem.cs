// -----------------------------------------------------------------------
// <copyright file="ActiveAgentWorkItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ActiveAgentWorkItem(
    string Title,
    string Subtitle,
    string StatusLabel,
    MaterialIconKind Icon,
    bool IsRunning,
    bool CanCancel,
    Guid? PreparationRequestId,
    ChatContext? NavigationChatContext,
    bool OpenChat,
    AggregateChatScope? NavigationAggregateScope = null,
    ChatConversationKey? InFlightChatKey = null)
{
    public bool HasSubtitle
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Subtitle);
        }
    }

    public bool CanNavigate
    {
        get
        {
            return NavigationChatContext is not null || NavigationAggregateScope is not null || OpenChat;
        }
    }
}