// -----------------------------------------------------------------------
// <copyright file="ChatMessageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Desktop.Models;

internal sealed record ChatMessageItem(
    ChatMessage Message,
    bool IsOwner,
    bool IsAgent,
    bool IsHarness,
    bool IsPendingOptimistic = false,
    INotifyPropertyChanged? QuestionChin = null,
    INotifyPropertyChanged? ActionEventCard = null)
{
    public string DisplayAuthor
    {
        get
        {
            return Message.Author;
        }
    }

    public string Text
    {
        get
        {
            return Message.Text;
        }
    }

    public string TimestampLabel
    {
        get
        {
            return Message.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        }
    }

    public bool HasRunId
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Message.RunId);
        }
    }

    public string? RunIdTooltip
    {
        get
        {
            return HasRunId ? $"Run {Message.RunId}" : null;
        }
    }

    public bool HasQuestionChin
    {
        get
        {
            return QuestionChin is not null;
        }
    }

    public bool IsActionEvent
    {
        get
        {
            return ActionEventCard is not null;
        }
    }

    internal static ChatMessageItem FromMessage(
        ChatMessage message,
        bool isPendingOptimistic = false,
        INotifyPropertyChanged? questionChin = null,
        INotifyPropertyChanged? actionEventCard = null)
    {
        var isOwner = string.Equals(message.Author, "Owner", StringComparison.OrdinalIgnoreCase);
        var isHarness = string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase) && actionEventCard is null;
        var isAgent = !isOwner && !isHarness && actionEventCard is null;
        return new(message, isOwner, isAgent, isHarness, isPendingOptimistic, questionChin, actionEventCard);
    }
}