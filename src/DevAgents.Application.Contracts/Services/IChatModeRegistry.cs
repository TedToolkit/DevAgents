// -----------------------------------------------------------------------
// <copyright file="IChatModeRegistry.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Contracts.Services;

public interface IChatModeRegistry
{
    IReadOnlyList<ChatModeDefinition> GetModes(ChatContext context);

    IReadOnlyList<ChatModeDefinition> GetAggregateModes(AggregateChatScope scope);

    ChatModeDefinition ResolveDefault(ChatContext context);

    ChatModeDefinition ResolveDefault(AggregateChatScope scope);

    ChatModeDefinition? Find(ChatModeId id);

    bool IsAllowed(ChatContext context, ChatModeId mode);

    bool IsAllowed(AggregateChatScope scope, ChatModeId mode);
}