// -----------------------------------------------------------------------
// <copyright file="ChatProjectData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Application.Chat;

public sealed record ChatProjectData(int SchemaVersion, Guid WorkspaceId, RepositoryIdentity Project,
    IReadOnlyList<ScopedChatMessage> Messages, IReadOnlyList<ChatProposal> Proposals)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ChatHistoryBoundary>? HistoryBoundaries { get; init; }

    public IReadOnlyList<ChatMessage> Conversation(ChatContext context)
    {
        var messages = Messages.Where(item => item.Context == context).Select(item => item.Message);
        var boundary = HistoryBoundaries?.LastOrDefault(item => item.Context == context);
        return boundary is null ? messages.ToArray()
            : messages.SkipWhile(item => item.Id != boundary.ThroughMessageId).Skip(1).ToArray();
    }

    public ChatProjectData ClearConversation(ChatContext context)
    {
        var messages = Conversation(context);
        return messages.Count == 0 ? this
            : this with { HistoryBoundaries = [.. HistoryBoundaries ?? [], new ChatHistoryBoundary(context, messages[^1].Id),], };
    }

    public static ChatProjectData Empty(in Guid workspaceId, RepositoryIdentity project)
    {
        return new(1, workspaceId, project, [], []);
    }

    public void Validate(in Guid workspaceId, RepositoryIdentity project)
    {
        if (SchemaVersion == 1 && workspaceId != Guid.Empty && WorkspaceId == workspaceId && Project == project
            && Messages is not null && Proposals is not null
            && !Messages.Any(item => item is null || !ValidScope(item.Context)
                || item.Message is null || item.Message.Id == Guid.Empty || item.Message.At == default
                || string.IsNullOrWhiteSpace(item.Message.Author) || string.IsNullOrWhiteSpace(item.Message.Text)
                || !ValidQuestions(item.Message.Questions)
                || !ValidActionEvent(item.Message.ActionEvent))
            && Messages.Select(item => item.Message.Id).Distinct().Count() == Messages.Count
            && ValidHistoryBoundaries()
            && !Proposals.Any(item => item is null || item.Decision is null || !ValidScope(item.Decision.Context)
                || !item.IsValid() || !Messages.Any(message => message.Context == item.Decision.Context
                    && message.Message.Id == item.SourceMessageId && message.Message.Author == "Owner"))
            && Proposals.GroupBy(item => item.Decision.Id).All(ValidHistory))
        {
            return;
        }

        throw new InvalidDataException("Chat state is invalid. The existing file has been preserved.");
    }

    private bool ValidHistoryBoundaries()
    {
        if (HistoryBoundaries is not { Count: > 0, } boundaries)
        {
            return true;
        }

        var positions = Messages.Select((message, index) => (message, index)).ToDictionary(item => item.message.Message.Id);
        var latest = new Dictionary<ChatContext, int>();
        foreach (var boundary in boundaries)
        {
            if (boundary is null || !ValidScope(boundary.Context)
                || !positions.TryGetValue(boundary.ThroughMessageId, out var source) || source.message.Context != boundary.Context
                || (latest.TryGetValue(boundary.Context, out var previous) && source.index <= previous))
            {
                return false;
            }

            latest[boundary.Context] = source.index;
        }

        return true;
    }

    private static bool ValidHistory(IEnumerable<ChatProposal> history)
    {
        var ordered = history.OrderBy(item => item.Decision.Revision).ToArray();
        return ordered.Select(item => item.Decision.Revision).SequenceEqual(Enumerable.Range(1, ordered.Length))
            && ordered.Select(item => item.Decision.Context).Distinct().Count() == 1
            && ordered.Select(item => item.Decision.Kind).Distinct().Count() == 1
            && ordered.Take(ordered.Length - 1).All(item => item.Decision.State == ChatDecisionState.Superseded);
    }

    public static string Digest(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public void ValidateTransition(ChatProjectData previous)
    {
        ArgumentNullException.ThrowIfNull(previous);
        var previousBoundaries = previous.HistoryBoundaries ?? [];
        var boundaries = HistoryBoundaries ?? [];
        if (Messages.Count >= previous.Messages.Count && previous.Messages.SequenceEqual(Messages.Take(previous.Messages.Count))
            && previousBoundaries.SequenceEqual(boundaries.Take(previousBoundaries.Count))
            && Proposals.Count >= previous.Proposals.Count
            && previous.Proposals.Zip(Proposals).All(pair => pair.First.PreservesHistory(pair.Second))
            && Proposals.Skip(previous.Proposals.Count).All(item => item.ApprovedAt is null
                && (item.Decision.State == ChatDecisionState.Pending
                    || item.Decision is { State: ChatDecisionState.Completed, Issue: not null, })))
        {
            return;
        }

        throw new InvalidOperationException("Chat history and immutable proposal payloads cannot be rewritten.");
    }

    private static bool ValidQuestions(IReadOnlyList<ChatQuestion>? questions)
    {
        return questions?.All(question => !string.IsNullOrWhiteSpace(question?.Id)
                && !string.IsNullOrWhiteSpace(question.Prompt)
                && question.Options is { Count: > 0, }
                && question.Options.All(option => !string.IsNullOrWhiteSpace(option?.Label))) ?? true;
    }

    private bool ValidActionEvent(ChatActionEvent? actionEvent)
    {
        if (actionEvent is null)
        {
            return true;
        }

        return Enum.IsDefined(actionEvent.Kind)
            && !string.IsNullOrWhiteSpace(actionEvent.Summary)
            && (actionEvent.TargetContext is null || ValidScope(actionEvent.TargetContext))
            && (actionEvent.Details?.All(detail =>
                !string.IsNullOrWhiteSpace(detail?.Label) && !string.IsNullOrWhiteSpace(detail.Value)) ?? true);
    }

    private bool ValidScope(ChatContext context)
    {
        if (context is null || context.WorkspaceId == Guid.Empty || context.Project != Project
            || context.TaskId is <= 0 || context.PreparationId == Guid.Empty
            || context.IssueId is <= 0 || context.ReviewId is <= 0
            || (context.Tab is { } tab && !Enum.IsDefined(tab)))
        {
            return false;
        }

        var itemCount = (context.TaskId is not null ? 1 : 0)
            + (context.PreparationId is not null ? 1 : 0)
            + (context.IssueId is not null ? 1 : 0)
            + (context.ReviewId is not null ? 1 : 0);
        return itemCount == 0 || (itemCount == 1 && context.Tab is null);
    }
}