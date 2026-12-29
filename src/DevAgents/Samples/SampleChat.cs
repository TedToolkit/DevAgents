// -----------------------------------------------------------------------
// <copyright file="SampleChat.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json.Nodes;

using DevAgents.Agents;
using DevAgents.Agents.Chat;
using DevAgents.Application.Agents;
using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

namespace DevAgents.Samples;

internal sealed class SampleChat(SampleWorkspace workspace, IAgentExecutionGateway agents, IAppearanceService appearance)
    : IChatService, IDisposable
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<object, IReadOnlyList<ChatMessage>> _history = [];

    private readonly Lazy<DirectoryInfo> _directory = new(() => Directory.CreateTempSubdirectory("DevAgents-Chat-"));

    private IReadOnlyList<ChatMessage> Read(object scope)
    {
        return _history.GetValueOrDefault(scope) ?? [];
    }

    private async Task AskAsync(object scope, ChatModeId mode, string? text, IReadOnlyList<ChatImage>? images,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (mode != ChatModeId.Ask)
        {
            throw new InvalidOperationException("Only discussion is available with sample data.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var (summary, assignment) = workspace.ChatContextFor(scope);
        var previous = Read(scope);
        var resume = previous.LastOrDefault(item => item.Runtime is not null && !string.IsNullOrWhiteSpace(item.SessionId));
        var owner = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Owner", text.Trim(), ModeId: mode);
        var turns = previous.Append(owner).ToArray();
        var history = new JsonArray();
        foreach (var turn in turns.TakeLast(20))
        {
            history.Add(new JsonObject() { ["author"] = turn.Author, ["text"] = turn.Text, });
        }

        var language = OutputLanguageResolver.Resolve(null, appearance.State.ResolvedCulture);
        var prompt = scope is ChatContext context
            ? ChatPromptBuilder.BuildProjectPrompt(context, summary, "", history.ToJsonString(), language, mode, [mode,])
            : ChatPromptBuilder.BuildAggregatePrompt((AggregateChatScope)scope, summary, history.ToJsonString(), language, mode, [mode,]);
        var directory = _directory.Value.FullName;
        _history[scope] = turns;
        var result = await agents.AnalyzeAsync(directory, prompt, null, ChatReplySchema.CreateSchema(), null, cancellationToken,
            roleAssignment: assignment, resumeSessionId: resume?.SessionId, resumeSessionRuntime: resume?.Runtime,
            resumeSessionProfileDirectory: resume?.ProfileDirectory, images: images).ConfigureAwait(false);
        if (result.Status != AgentRunStatus.Completed || result.IsPartial || string.IsNullOrWhiteSpace(result.FinalResponse))
        {
            await agents.ArchiveSessionAsync(result, directory, CancellationToken.None).ConfigureAwait(false);
            throw new InvalidOperationException("The interactive runtime did not return a complete response.");
        }

        var (reply, questions) = ChatReplyParser.Parse(result.FinalResponse);
        var message = new ChatMessage(Guid.NewGuid(), DateTimeOffset.UtcNow, "Agent", reply, result.RunId, questions,
            ModeId: mode, Runtime: result.Runtime, ModelId: result.ModelId, ReasoningEffort: result.ReasoningEffort,
            TokenUsage: result.TokenUsage, SessionId: result.SessionId, ProfileDirectory: result.ProfileDirectory);
        _history.TryUpdate(scope, [.. turns, message,], turns);
    }

    private Task FinishAsync(object scope, in CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _history.TryRemove(scope, out var messages)
            ? agents.ArchiveSessionsAsync(AgentSessionRef.FromMessages(messages, _directory.Value.FullName), cancellationToken)
            : Task.CompletedTask;
    }

    public Task<AggregateChatSnapshot> ReadAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        return Task.FromResult(new AggregateChatSnapshot(scope, Read(scope), [], agents.InteractiveBusy));
    }

    public Task<AggregateChatSnapshot> SendAggregateAsync(AggregateChatScope scope, string text, CancellationToken cancellationToken)
    {
        return SendAggregateModeAsync(scope, ChatModeId.Ask, text, cancellationToken);
    }

    public async Task<AggregateChatSnapshot> SendAggregateModeAsync(AggregateChatScope scope, ChatModeId mode, string? text,
        CancellationToken cancellationToken, IReadOnlyList<ChatImage>? images = null)
    {
        await AskAsync(scope, mode, text, images, cancellationToken).ConfigureAwait(false);
        return await ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AggregateChatSnapshot> ClearAggregateAsync(AggregateChatScope scope, CancellationToken cancellationToken)
    {
        await FinishAsync(scope, cancellationToken).ConfigureAwait(false);
        return await ReadAggregateAsync(scope, cancellationToken).ConfigureAwait(false);
    }

    public Task<ChatSnapshot> ReadAsync(ChatContext context, CancellationToken cancellationToken)
    {
        return Task.FromResult(new ChatSnapshot(context, Read(context), [], [], agents.InteractiveBusy));
    }

    public async Task<ChatSnapshot> ClearAsync(ChatContext context, CancellationToken cancellationToken)
    {
        await FinishAsync(context, cancellationToken).ConfigureAwait(false);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public Task<ChatSnapshot> SendAsync(ChatContext context, string text, ChatIntent intent, Guid? proposalId, int? expectedRevision,
        CancellationToken cancellationToken)
    {
        return intent == ChatIntent.Discuss
            ? SendModeAsync(context, ChatModeId.Ask, text, proposalId, expectedRevision, cancellationToken)
            : throw new InvalidOperationException("Only discussion is available with sample data.");
    }

    public async Task<ChatSnapshot> SendModeAsync(ChatContext context, ChatModeId mode, string? text, Guid? proposalId,
        int? expectedRevision, CancellationToken cancellationToken, string? targetBranch = null, IReadOnlyList<ChatImage>? images = null)
    {
        await AskAsync(context, mode, text, images, cancellationToken).ConfigureAwait(false);
        return await ReadAsync(context, cancellationToken).ConfigureAwait(false);
    }

    public Task<ChatSnapshot> DecideAsync(ChatContext context, Guid proposalId, int revision, bool approve,
        CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<ChatSnapshot> RetryAsync(ChatContext context, Guid proposalId, int revision, CancellationToken cancellationToken)
    {
        throw new InvalidOperationException("This operation is unavailable with sample data.");
    }

    public Task<IReadOnlyList<ActiveChatSessionSummary>> ListActiveSessionsAsync(CancellationToken cancellationToken)
    {
        var sessions = _history.Where(item => item.Key is ChatContext && item.Value.Count > 0)
            .Select(item =>
            {
                var context = (ChatContext)item.Key;
                var last = item.Value[^1];
                var project = workspace.State.Projects.FirstOrDefault(p => p.Registration.Identity == context.Project);
                return new ActiveChatSessionSummary(context, project?.Registration.LastKnownFullName ?? "",
                    last.At, last.Author, last.Text, item.Value.Count, 0);
            })
            .OrderByDescending(item => item.LastMessageAt).Take(20).ToArray();
        return Task.FromResult<IReadOnlyList<ActiveChatSessionSummary>>(sessions);
    }

    public void Dispose()
    {
        if (!_directory.IsValueCreated)
        {
            return;
        }

        try
        {
            _directory.Value.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A runtime may still hold the directory or have created files in it.
        }
    }
}