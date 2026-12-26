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
    INotifyPropertyChanged? ActionEventCard = null,
    IReadOnlyList<ChatQuestionAnswerItem>? StructuredAnswers = null)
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

    public string MetadataTooltip
    {
        get
        {
            if (IsOwner)
            {
                return TimestampLabel;
            }

            return HasRunId
                ? $"{DisplayAuthor} · {TimestampLabel} · Run {Message.RunId}"
                : $"{DisplayAuthor} · {TimestampLabel}";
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
        var structuredAnswers = isOwner ? ParseStructuredAnswers(message.Text) : null;
        return new(message, isOwner, isAgent, isHarness, isPendingOptimistic, questionChin, actionEventCard, structuredAnswers);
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
            var separatorLength = 3;
            var separatorIndex = body.IndexOf("?: ", StringComparison.Ordinal);
            if (separatorIndex < 0)
            {
                separatorIndex = body.IndexOf("？: ", StringComparison.Ordinal);
            }

            if (separatorIndex >= 0)
            {
                separatorIndex++;
                separatorLength = 2;
            }
            else
            {
                separatorIndex = body.IndexOf(": ", StringComparison.Ordinal);
                separatorLength = 2;
            }

            if (separatorIndex <= 0)
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            var question = body[..separatorIndex].Trim();
            var answer = body[(separatorIndex + separatorLength)..].Trim();
            if (string.IsNullOrEmpty(question) || string.IsNullOrEmpty(answer))
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            items[index] = new(question, answer, index > 0);
        }

        return items;
    }
}