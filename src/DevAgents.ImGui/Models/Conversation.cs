// -----------------------------------------------------------------------
// <copyright file="Conversation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

internal sealed class Conversation(ChatContext? context, AggregateChatScope? scope, IChatModeRegistry registry)
{
    public ChatContext? Context
    {
        get
        {
            return context;
        }
    }

    public AggregateChatScope? Scope
    {
        get
        {
            return scope;
        }
    }

    public IReadOnlyList<ChatModeDefinition> Modes { get; } = context is null
        ? registry.GetAggregateModes(scope!) : registry.GetModes(context);

    public ChatModeId Mode { get; set; } = context is null
        ? registry.ResolveDefault(scope!).Id : registry.ResolveDefault(context).Id;

    public IReadOnlyList<ChatMessage> Messages { get; private set; } = [];

    public IReadOnlyList<ChatDecision> Pending { get; private set; } = [];

    public ProjectDestination? Destination { get; set; }

    public ChatDecision? Revision { get; set; }

    public List<ChatAttachment> Images { get; } = [];

    public string Draft { get; set; } = "";

    public string Branch { get; set; } = "";

    public int EditorId { get; set; }

    public string? Sending { get; set; }

    public string? Preview { get; set; }

    public bool Follow { get; set; } = true;

    public float LastScroll { get; set; }

    public float FollowHeight { get; set; }

    public bool Reading { get; set; }

    public string[]? Branches { get; set; }

    public QuestionAnswers? Answers { get; set; }

    public bool NeedsBranch
    {
        get
        {
            return Context is not null && Mode is ChatModeId.AuditBranch or ChatModeId.DraftIssue;
        }
    }

    public bool Started { get; set; }

    public bool Stopped { get; set; }

    public bool Active
    {
        get
        {
            return Started || Modes.Count == 1 || Messages.Count > 0 || Sending is not null || Pending.Count > 0
                || Stopped || Draft.Length > 0 || Images.Count > 0;
        }
    }

    public void Reset()
    {
        Started = false;
        Stopped = false;
        Draft = "";
        Branch = "";
        Branches = null;
        Answers = null;
        Destination = null;
        Images.Clear();
        Revision = null;
        Follow = true;
        FollowHeight = 0;
        EditorId++;
        Mode = Modes.FirstOrDefault(mode => mode.IsDefault)?.Id ?? Modes[0].Id;
    }

    private void RestoreMode()
    {
        if (Started || Messages.LastOrDefault(item => item.ModeId.HasValue)?.ModeId is not { } mode)
        {
            return;
        }

        if (Modes.Any(item => item.Id == mode))
        {
            Mode = mode;
        }
    }

    public void Apply(ChatSnapshot snapshot)
    {
        Messages = snapshot.Messages;
        Pending = snapshot.Pending;
        RestoreMode();
    }

    public void Apply(AggregateChatSnapshot snapshot)
    {
        Messages = snapshot.Messages;
        Pending = snapshot.Pending;
        RestoreMode();
    }
}