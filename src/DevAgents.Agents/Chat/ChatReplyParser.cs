// -----------------------------------------------------------------------
// <copyright file="ChatReplyParser.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Agents.Chat;

public static class ChatReplyParser
{
    private const int MAX_QUESTIONS = 4;

    private const int MAX_OPTIONS = 6;

    public static (string Text, IReadOnlyList<ChatQuestion>? Questions) Parse(string rawResponse)
    {
        var (text, questions, _) = ParseDetailed(rawResponse);
        return (text, questions);
    }

    public static (string Text, IReadOnlyList<ChatQuestion>? Questions, ChatModeSwitchSuggestion? SuggestedModeSwitch) ParseDetailed(
        string rawResponse)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawResponse);
        var trimmed = rawResponse.Trim();
        var candidate = UnwrapJsonFence(trimmed);
        if (candidate.Length > 0 && candidate[0] == '{')
        {
            try
            {
                var parsed = JsonSerializer.Deserialize(candidate, ChatReplyJsonContext.Default.ChatReplyResponse);
                if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.Reply))
                {
                    var questions = NormalizeQuestions(parsed.Questions);
                    var modeSwitch = NormalizeModeSwitch(parsed.SuggestedModeSwitch);
                    return (parsed.Reply.Trim(), questions.Count > 0 ? questions : null, modeSwitch);
                }
            }
            catch (JsonException)
            {
                // Fall back to plain text when the runtime returns an unstructured reply.
            }
        }

        return (trimmed, null, null);
    }

    private static ChatModeSwitchSuggestion? NormalizeModeSwitch(ChatReplyModeSwitchResponse? raw)
    {
        if (raw is null || string.IsNullOrWhiteSpace(raw.TargetMode) || string.IsNullOrWhiteSpace(raw.Reason))
        {
            return null;
        }

        if (!Enum.TryParse<ChatModeId>(raw.TargetMode.Trim(), ignoreCase: true, out var targetMode)
            || !Enum.IsDefined(targetMode))
        {
            return null;
        }

        var suggestedPrompt = string.IsNullOrWhiteSpace(raw.SuggestedPrompt) ? null : raw.SuggestedPrompt.Trim();
        return new(targetMode, raw.Reason.Trim(), suggestedPrompt);
    }

    private static string UnwrapJsonFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstNewLine = text.IndexOf('\n', StringComparison.Ordinal);
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (firstNewLine < 0 || lastFence <= firstNewLine)
        {
            return text;
        }

        return text[(firstNewLine + 1)..lastFence].Trim();
    }

    internal static List<ChatQuestion> NormalizeQuestions(IReadOnlyList<ChatReplyQuestionResponse>? rawQuestions)
    {
        if (rawQuestions is not { Count: > 0, })
        {
            return [];
        }

        var result = new List<ChatQuestion>();
        var index = 0;
        foreach (var raw in rawQuestions)
        {
            if (raw is null || string.IsNullOrWhiteSpace(raw.Prompt))
            {
                continue;
            }

            var options = NormalizeOptions(raw.Options);
            if (options.Length == 0)
            {
                continue;
            }

            index++;
            var id = string.IsNullOrWhiteSpace(raw.Id) ? $"q{index}" : raw.Id.Trim();
            result.Add(new ChatQuestion(id, raw.Prompt.Trim(), options, raw.AllowMultiple, AllowCustomAnswer: true));
            if (result.Count >= MAX_QUESTIONS)
            {
                break;
            }
        }

        return result;
    }

    private static ChatQuestionOption[] NormalizeOptions(IReadOnlyList<ChatReplyOptionResponse>? rawOptions)
    {
        if (rawOptions is not { Count: > 0, })
        {
            return Array.Empty<ChatQuestionOption>();
        }

        return rawOptions
            .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.Label))
            .Select(item => new ChatQuestionOption(
                item.Label!.Trim(),
                string.IsNullOrWhiteSpace(item.Description) ? null : item.Description.Trim(),
                item.IsRecommended))
            .OrderByDescending(item => item.IsRecommended)
            .Take(MAX_OPTIONS)
            .ToArray();
    }
}