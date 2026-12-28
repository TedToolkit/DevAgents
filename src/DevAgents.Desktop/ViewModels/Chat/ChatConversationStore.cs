// -----------------------------------------------------------------------
// <copyright file="ChatConversationStore.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Desktop.Models;

namespace DevAgents.Desktop.ViewModels;

internal sealed class ChatConversationStore
{
    public Dictionary<ChatContext, List<ChatFieldSuggestionCard>> FieldSuggestions { get; } = [];

    public Dictionary<ChatConversationKey, string> Drafts { get; } = [];

    public Dictionary<ChatConversationKey, ChatModeId> ActiveSessions { get; } = [];

    public Dictionary<ChatConversationKey, ProjectPlannerViewModel> ProjectPlanners { get; } = [];

    public Dictionary<ChatConversationKey, string> AuditBranches { get; } = [];

    public Dictionary<ChatConversationKey, ChatSnapshot> ProjectCache { get; } = [];

    public Dictionary<ChatConversationKey, AggregateChatSnapshot> AggregateCache { get; } = [];

    public Dictionary<ChatConversationKey, InFlightChatRequest> InFlight { get; } = [];

    public Dictionary<ChatConversationKey, StoppedChatTurn> Stopped { get; } = [];

    public HashSet<Guid> ExpandedActionEventIds { get; } = [];

    public bool HasInFlight
    {
        get
        {
            return InFlight.Count > 0;
        }
    }

    public string GetDraft(in ChatConversationKey key)
    {
        return Drafts.GetValueOrDefault(key, "");
    }

    public void SetDraft(in ChatConversationKey key, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            Drafts.Remove(key);
            return;
        }

        Drafts[key] = value;
    }

    public void SetActionEventExpanded(in Guid messageId, bool isExpanded)
    {
        if (isExpanded)
        {
            ExpandedActionEventIds.Add(messageId);
            return;
        }

        ExpandedActionEventIds.Remove(messageId);
    }

    public void RemoveSession(in ChatConversationKey key)
    {
        ActiveSessions.Remove(key);
        AuditBranches.Remove(key);
        ProjectPlanners.Remove(key);
        Stopped.Remove(key);
    }

    public void ClearCaches()
    {
        ProjectCache.Clear();
        AggregateCache.Clear();
        FieldSuggestions.Clear();
    }
}