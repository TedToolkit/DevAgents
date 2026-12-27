// -----------------------------------------------------------------------
// <copyright file="ChatMessageItem.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.ComponentModel;
using System.Globalization;

using DevAgents.Application.Contracts.Dtos;

using Material.Icons;

namespace DevAgents.Desktop.Models;

internal sealed record ChatMessageItem(
    ChatMessage Message,
    bool IsOwner,
    bool IsAgent,
    bool IsHarness,
    bool IsPresetTrigger = false,
    bool IsPendingOptimistic = false,
    INotifyPropertyChanged? QuestionChin = null,
    INotifyPropertyChanged? ActionEventCard = null,
    IReadOnlyList<ChatQuestionAnswerItem>? StructuredAnswers = null,
    ChatModeSwitchSuggestionItem? ModeSwitchSuggestion = null,
    string? PresetTriggerText = null,
    MaterialIconKind PresetTriggerIcon = MaterialIconKind.LightningBoltOutline,
    IReadOnlyList<ChatQuestionAnswerItem>? AnsweredItems = null,
    string? AnsweredText = null)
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

    public string PresetTriggerLabel
    {
        get
        {
            return string.IsNullOrWhiteSpace(PresetTriggerText) ? Message.Text : PresetTriggerText;
        }
    }

    public string PresetTriggerTooltip
    {
        get
        {
            return $"{PresetTriggerLabel} · {TimestampLabel}";
        }
    }

    public RuntimeKind Runtime
    {
        get
        {
            return Message.Runtime ?? RuntimeKind.Codex;
        }
    }

    public bool HasRuntime
    {
        get
        {
            return Message.Runtime is not null;
        }
    }

    public bool IsDeterministicHarnessCard
    {
        get
        {
            return IsAgent && string.Equals(Message.Author, "Harness", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool ShowFallbackRobotIcon
    {
        get
        {
            return IsAgent && !HasRuntime && !IsDeterministicHarnessCard;
        }
    }

    public string ModelDisplayText
    {
        get
        {
            return FormatModelDisplay(Message);
        }
    }

    public bool HasModelDisplay
    {
        get
        {
            return !string.IsNullOrWhiteSpace(ModelDisplayText);
        }
    }

    public string AvatarTooltip
    {
        get
        {
            if (IsDeterministicHarnessCard)
            {
                return Localization.Chat.HarnessAvatarTip;
            }

            if (Message.Runtime is not { } runtime)
            {
                return DisplayAuthor;
            }

            var model = string.IsNullOrWhiteSpace(Message.ModelId) ? null : Message.ModelId.Trim();
            var effort = string.IsNullOrWhiteSpace(Message.ReasoningEffort) ? null : Message.ReasoningEffort.Trim();
            if (model is null)
            {
                return runtime.ToString();
            }

            return effort is null ? $"{runtime} · {model}" : $"{runtime} · {model} ({effort})";
        }
    }

    public string TokenText
    {
        get
        {
            return FormatCompactTokens(Message.TokenUsage);
        }
    }

    public bool HasTokens
    {
        get
        {
            return !string.IsNullOrWhiteSpace(TokenText);
        }
    }

    public string TokenTooltip
    {
        get
        {
            return FormatTokenBreakdown(Message.TokenUsage);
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

    public bool HasModeSwitchSuggestion
    {
        get
        {
            return ModeSwitchSuggestion is not null;
        }
    }

    public bool IsLongMessage
    {
        get
        {
            return IsAgent && IsLongMarkdown(Message.Text);
        }
    }

    public double BodyMaxHeight
    {
        get
        {
            return IsLongMessage ? 220 : double.PositiveInfinity;
        }
    }

    public bool HasQuestionsInMessage
    {
        get
        {
            return Message.Questions is { Count: > 0, };
        }
    }

    public bool HasPendingQuestion
    {
        get
        {
            return HasQuestionsInMessage && QuestionChin is not null;
        }
    }

    public bool IsAnsweredQuestion
    {
        get
        {
            return HasQuestionsInMessage && QuestionChin is null;
        }
    }

    public bool ShowExpandBar
    {
        get
        {
            return IsLongMessage || HasQuestionsInMessage;
        }
    }

    public bool ShowQuestionStatusBadge
    {
        get
        {
            return HasQuestionsInMessage;
        }
    }

    public bool HasAnsweredReply
    {
        get
        {
            return (AnsweredItems is { Count: > 0, }) || !string.IsNullOrWhiteSpace(AnsweredText);
        }
    }

    public string ExpandButtonText
    {
        get
        {
            return HasPendingQuestion ? Localization.Chat.ExpandAndAnswer : Localization.Chat.ExpandMessage;
        }
    }

    public string QuestionStatusBadgeText
    {
        get
        {
            return HasPendingQuestion ? Localization.Chat.QuestionPendingBadge : Localization.Chat.QuestionAnsweredBadge;
        }
    }

    internal static ChatMessageItem FromMessage(
        ChatMessage message,
        bool isPendingOptimistic = false,
        INotifyPropertyChanged? questionChin = null,
        INotifyPropertyChanged? actionEventCard = null,
        ChatModeSwitchSuggestionItem? modeSwitchSuggestion = null,
        string? presetTriggerText = null,
        MaterialIconKind presetTriggerIcon = MaterialIconKind.LightningBoltOutline,
        IReadOnlyList<ChatQuestionAnswerItem>? answeredItems = null,
        string? answeredText = null)
    {
        var isOwnerRaw = string.Equals(message.Author, "Owner", StringComparison.OrdinalIgnoreCase);
        var isPresetTrigger = isOwnerRaw && message.IsPresetTrigger && actionEventCard is null;
        var isOwner = isOwnerRaw && !isPresetTrigger;
        var isRichHarness = string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase)
            && (message.Text.Contains('\n', StringComparison.Ordinal)
                || message.ModeId is ChatModeId.RecentDigest or ChatModeId.ExplainBlockers
                    or ChatModeId.AuditSetup or ChatModeId.AuditSettings);
        var isHarness = string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase)
            && !isRichHarness && actionEventCard is null;
        var isAgent = !isOwner && !isPresetTrigger && !isHarness && actionEventCard is null;
        var structuredAnswers = isOwner ? ParseStructuredAnswers(message.Text) : null;
        return new(message, isOwner, isAgent, isHarness, isPresetTrigger, isPendingOptimistic, questionChin, actionEventCard,
            structuredAnswers, modeSwitchSuggestion, presetTriggerText, presetTriggerIcon, answeredItems, answeredText);
    }

    internal static string FormatModelDisplay(RuntimeKind runtime, string? modelId, string? reasoningEffort)
    {
        var model = string.IsNullOrWhiteSpace(modelId) ? null : modelId.Trim();
        var effort = string.IsNullOrWhiteSpace(reasoningEffort) ? null : reasoningEffort.Trim();
        if (model is null)
        {
            return runtime.ToString();
        }

        return effort is null ? model : $"{model} · {effort}";
    }

    private static string FormatModelDisplay(ChatMessage message)
    {
        if (string.Equals(message.Author, "Harness", StringComparison.OrdinalIgnoreCase))
        {
            return Localization.Tasks.StageActorHarness;
        }

        if (message.Runtime is null)
        {
            return "";
        }

        return FormatModelDisplay(message.Runtime.Value, message.ModelId, message.ReasoningEffort);
    }

    private static string FormatCompactTokens(AgentTokenUsage? usage)
    {
        if (usage?.EffectiveTotal is not { } total || total <= 0)
        {
            return "";
        }

        return total >= 1000
            ? string.Create(CultureInfo.InvariantCulture, $"{total / 1000.0:0.#}k")
            : total.ToString(CultureInfo.InvariantCulture);
    }

    private static string FormatTokenBreakdown(AgentTokenUsage? usage)
    {
        if (usage?.EffectiveTotal is not { } total || total <= 0)
        {
            return "";
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"Total: {total:N0} (in: {usage.InputTokens ?? 0:N0}, out: {usage.OutputTokens ?? 0:N0})");
    }

    private static ChatQuestionAnswerItem[] ParseStructuredAnswers(string text)
    {
        var lines = text.Split(['\r', '\n',], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            return Array.Empty<ChatQuestionAnswerItem>();
        }

        if (lines.Length == 1 && !lines[0].StartsWith("- ", StringComparison.Ordinal))
        {
            return Array.Empty<ChatQuestionAnswerItem>();
        }

        var items = new ChatQuestionAnswerItem[lines.Length];
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var normalized = line.StartsWith("- ", StringComparison.Ordinal) ? line[2..].TrimStart() : line;
            var separator = normalized.IndexOf(": ", StringComparison.Ordinal);
            if (separator <= 0 || separator >= normalized.Length - 2)
            {
                return Array.Empty<ChatQuestionAnswerItem>();
            }

            items[index] = new(normalized[..separator].Trim(), normalized[(separator + 2)..].Trim(), index > 0);
        }

        return items;
    }

    internal static bool IsLongMarkdown(string text, int minLength = 480, int minLineBreaks = 9)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Length >= minLength)
        {
            return true;
        }

        var lineBreaks = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n' && ++lineBreaks >= minLineBreaks)
            {
                return true;
            }
        }

        return false;
    }
}