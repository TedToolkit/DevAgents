// -----------------------------------------------------------------------
// <copyright file="AggregateChatHistory.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Chat;

public sealed record AggregateChatHistory(AggregateChatScope Scope, IReadOnlyList<ChatMessage> Messages, int VisibleFrom = 0)
{
    [JsonIgnore]
    public IReadOnlyList<ChatMessage> VisibleMessages
    {
        get
        {
            return Messages.Skip(VisibleFrom).ToArray();
        }
    }

    public void Validate(AggregateChatScope scope)
    {
        if (Scope == scope && Messages is not null && VisibleFrom >= 0 && VisibleFrom <= Messages.Count
            && Messages.All(message => message is not null && message.Id != Guid.Empty && !string.IsNullOrWhiteSpace(message.Text))
            && Messages.Select(message => message.Id).Distinct().Count() == Messages.Count)
        {
            return;
        }

        throw new InvalidDataException("Invalid aggregate Chat history.");
    }
}