// -----------------------------------------------------------------------
// <copyright file="ChatMessageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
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
    INotifyPropertyChanged? ActionEventCard = null,
    IReadOnlyList<ChatQuestionAnswerItem>? StructuredAnswers = null,
    string? ModeBadgeLabel = null,
    ChatModeSwitchSuggestionItem? ModeSwitchSuggestion = null)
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
            var local = Message.At.ToLocalTime();
            var format = local.Date == DateTimeOffset.Now.Date ? "t" : "g";
            return local.ToString(format, CultureInfo.CurrentCulture);
        }
    }

    public string HoverMetaLabel
    {
        get
        {
            if (IsOwner)
            {
                return TimestampLabel;
            }

            if (IsAgent)
            {
                return HasRunId
                    ? $"{DisplayAuthor} · {TimestampLabel} · {Message.RunId}"
                    : $"{DisplayAuthor} · {TimestampLabel}";
            }

            return TimestampLabel;
        }
    }

    public bool HasRunId
    {
        get
        {
            return !string.IsNullOrWhiteSpace(Message.RunId);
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

    public IReadOnlyList<ChatQuestionAnswerItem> Answers
    {
        get
        {
            return StructuredAnswers ?? [];
        }
    }

    public bool HasStructuredAnswers
    {
        get
        {
            return StructuredAnswers is { Count: > 0, };
        }
    }

    public bool HasModeBadge
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ModeBadgeLabel);
        }
    }

    public bool HasModeSwitchSuggestion
    {
        get
        {
            return ModeSwitchSuggestion is not null;
        }
    }

    internal static ChatMessageItem FromMessage(
        ChatMessage message,
        bool isPendingOptimistic = false,
        INotifyPropertyChanged? questionChin = null,
        INotifyPropertyChanged? actionEventCard = null,
        string? modeBadgeLabel = null,
        ChatModeSwitchSuggestionItem? modeSwitchSuggestion = null)
    {
        var isOwner = string.Equals(message.Author, "Owner", StringComparison.OrdinalIgnoreCase);
        var isRichHarness = string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase)
            && (message.Text.Contains('\n', StringComparison.Ordinal)
                || message.ModeId is ChatModeId.RecentDigest or ChatModeId.ExplainBlockers
                    or ChatModeId.AuditSetup or ChatModeId.AuditSettings);
        var isHarness = string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase)
            && !isRichHarness && actionEventCard is null;
        var isAgent = !isOwner && !isHarness && actionEventCard is null;
        var structuredAnswers = isOwner ? ParseStructuredAnswers(message.Text) : null;
        return new(message, isOwner, isAgent, isHarness, isPendingOptimistic, questionChin, actionEventCard,
            structuredAnswers, modeBadgeLabel, modeSwitchSuggestion);
    }

    private static ChatQuestionAnswerItem[] ParseStructuredAnswers(string text)
    {
        var lines = text.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2)
        {
            return Array.Empty<ChatQuestionAnswerItem>();
        }

        var items = new ChatQuestionAnswerItem[lines.Length];
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (!line.StartsWith("- ", StringComparison.Ordinal))
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            var body = line[2..];
            var separatorIndex = body.IndexOf("?: ", StringComparison.Ordinal);
            if (separatorIndex < 0)
            {
                separatorIndex = body.IndexOf("？: ", StringComparison.Ordinal);
            }

            if (separatorIndex >= 0)
            {
                separatorIndex++;
            }
            else
            {
                separatorIndex = body.IndexOf(": ", StringComparison.Ordinal);
            }

            if (separatorIndex <= 0)
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            var question = body[..separatorIndex].Trim();
            var answer = body[(separatorIndex + 2)..].Trim();
            if (string.IsNullOrEmpty(question) || string.IsNullOrEmpty(answer))
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            items[index] = new(question, answer, index > 0);
        }

        return items;
    }
}