// -----------------------------------------------------------------------
// <copyright file="ChatConversationKey.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal readonly record struct ChatConversationKey(ChatContext? Project, AggregateChatScope? Aggregate)
{
    internal bool IsValid
    {
        get
        {
            return Project is not null || Aggregate is not null;
        }
    }

    internal static ChatConversationKey FromProject(ChatContext context)
    {
        return new(context, null);
    }

    internal static ChatConversationKey FromAggregate(AggregateChatScope scope)
    {
        return new(null, scope);
    }
}