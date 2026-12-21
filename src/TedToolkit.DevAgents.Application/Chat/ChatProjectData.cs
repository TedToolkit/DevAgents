// -----------------------------------------------------------------------
// <copyright file="ChatProjectData.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;

using TedToolkit.DevAgents.Application.Contracts.Dtos;

namespace TedToolkit.DevAgents.Application.Chat;

public sealed record ChatProjectData(int SchemaVersion, Guid WorkspaceId, RepositoryIdentity Project,
    IReadOnlyList<ScopedChatMessage> Messages, IReadOnlyList<ChatProposal> Proposals)
{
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
                || string.IsNullOrWhiteSpace(item.Message.Author) || string.IsNullOrWhiteSpace(item.Message.Text))
            && Messages.Select(item => item.Message.Id).Distinct().Count() == Messages.Count
            && !Proposals.Any(item => item is null || item.Decision is null || !ValidScope(item.Decision.Context)
                || !item.IsValid() || !Messages.Any(message => message.Context == item.Decision.Context
                    && message.Message.Id == item.SourceMessageId && message.Message.Author == "Owner"))
            && Proposals.GroupBy(item => item.Decision.Id).All(ValidHistory))
        {
            return;
        }

        throw new InvalidDataException("Chat state is invalid. The existing file has been preserved.");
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
        if (Messages.Count >= previous.Messages.Count && previous.Messages.SequenceEqual(Messages.Take(previous.Messages.Count))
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

    private bool ValidScope(ChatContext context)
    {
        return context is not null && context.WorkspaceId == WorkspaceId && context.Project == Project
            && context.TaskId is null or > 0 && context.PreparationId != Guid.Empty
            && (context.IssueId is null or > 0)
            && (context.TaskId is null || (context.PreparationId is null && context.IssueId is null))
            && (context.PreparationId is null || context.IssueId is null);
    }
}