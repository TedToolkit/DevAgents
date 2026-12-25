// -----------------------------------------------------------------------
// <copyright file="AgentActivityService.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Text.Json;

using DevAgents.Application.Contracts.Dtos;
using DevAgents.Application.Contracts.Services;

using TedToolkit.DependencyInjection;

namespace DevAgents.Application.Activity;

[Singleton]
public sealed class AgentActivityService : IAgentActivityService, IDisposable
{
    internal const int MAX_STORED_MESSAGES = 300;

    private readonly IAgentActivityStore _store;

    private readonly TimeProvider _time;

    private readonly SemaphoreSlim _gate = new(1);

    private AgentActivityState _state;

    private int _disposed;

    public AgentActivityService(IAgentActivityStore store, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _time = time ?? TimeProvider.System;
        AgentActivityMessage[] messages = [];
        string? error = null;
        try
        {
            messages = Normalize(store.Read());
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            error = "Could not read agent activity log.";
        }

        _state = new(messages, error);
    }

    public event EventHandler<AgentActivityStateChangedEventArgs>? Changed;

    public AgentActivityState State
    {
        get
        {
            return Volatile.Read(ref _state);
        }
    }

    public async Task<AgentActivityMessage> PublishAsync(AgentActivityMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        var normalized = message with
        {
            Id = message.Id == Guid.Empty ? Guid.NewGuid() : message.Id,
            Timestamp = message.Timestamp == default ? _time.GetUtcNow() : message.Timestamp,
        };

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = new List<AgentActivityMessage>(_state.Messages.Count + 1) { normalized, };
            var hasKey = !string.IsNullOrWhiteSpace(normalized.ReplacementKey);
            foreach (var existing in _state.Messages)
            {
                if (existing.Id == normalized.Id)
                {
                    continue;
                }

                if (hasKey
                    && normalized.Attention == AgentActivityAttention.ActionRequired
                    && existing.Attention == AgentActivityAttention.ActionRequired
                    && string.Equals(existing.ReplacementKey, normalized.ReplacementKey, StringComparison.Ordinal))
                {
                    next.Add(existing with { Attention = AgentActivityAttention.Superseded, IsRead = true, });
                    continue;
                }

                next.Add(existing);
            }

            var bounded = TrimBounded(next);
            SaveAndPublish(bounded);
            return normalized;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ResolveByKeyAsync(string replacementKey, AgentActivityAttention resolution, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(replacementKey);
        if (resolution is not (AgentActivityAttention.Resolved or AgentActivityAttention.Superseded))
        {
            throw new ArgumentOutOfRangeException(nameof(resolution), resolution, "Resolution must be Resolved or Superseded.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changed = false;
            var next = new List<AgentActivityMessage>(_state.Messages.Count);
            foreach (var item in _state.Messages)
            {
                if (item.Attention == AgentActivityAttention.ActionRequired
                    && string.Equals(item.ReplacementKey, replacementKey, StringComparison.Ordinal))
                {
                    next.Add(item with { Attention = resolution, IsRead = true, });
                    changed = true;
                }
                else
                {
                    next.Add(item);
                }
            }

            if (changed)
            {
                SaveAndPublish(next);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReconcileActiveAttentionAsync(string keyPrefix, IReadOnlyCollection<string> activeReplacementKeys,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPrefix);
        ArgumentNullException.ThrowIfNull(activeReplacementKeys);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = activeReplacementKeys as HashSet<string> ?? new(activeReplacementKeys, StringComparer.Ordinal);
            var changed = false;
            var next = new List<AgentActivityMessage>(_state.Messages.Count);
            foreach (var item in _state.Messages)
            {
                if (item.Attention == AgentActivityAttention.ActionRequired
                    && item.ReplacementKey is { Length: > 0, } key
                    && key.StartsWith(keyPrefix, StringComparison.Ordinal)
                    && !active.Contains(key))
                {
                    next.Add(item with { Attention = AgentActivityAttention.Resolved, IsRead = true, });
                    changed = true;
                }
                else
                {
                    next.Add(item);
                }
            }

            if (changed)
            {
                SaveAndPublish(next);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkReadAsync(Guid id, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changed = false;
            var next = new List<AgentActivityMessage>(_state.Messages.Count);
            foreach (var item in _state.Messages)
            {
                if (item.Id == id && !item.IsRead)
                {
                    next.Add(item with { IsRead = true, });
                    changed = true;
                }
                else
                {
                    next.Add(item);
                }
            }

            if (changed)
            {
                SaveAndPublish(next);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkAllReadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var changed = false;
            var next = new List<AgentActivityMessage>(_state.Messages.Count);
            foreach (var item in _state.Messages)
            {
                if (!item.IsRead)
                {
                    next.Add(item with { IsRead = true, });
                    changed = true;
                }
                else
                {
                    next.Add(item);
                }
            }

            if (changed)
            {
                SaveAndPublish(next);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearCompletedAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = _state.Messages
                .Where(item => item.Attention == AgentActivityAttention.ActionRequired)
                .ToArray();
            if (next.Length == _state.Messages.Count)
            {
                return;
            }

            SaveAndPublish(next);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _gate.Dispose();
    }

    private void SaveAndPublish(IReadOnlyList<AgentActivityMessage> messages)
    {
        try
        {
            _store.Write(messages);
            Publish(new(messages, null));
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            Publish(new(messages, "Could not save agent activity log."));
        }
    }

    private void Publish(AgentActivityState state)
    {
        Volatile.Write(ref _state, state);
        Changed?.Invoke(this, new AgentActivityStateChangedEventArgs(state));
    }

    private static AgentActivityMessage[] Normalize(IReadOnlyList<AgentActivityMessage> messages)
    {
        var ordered = messages
            .OrderByDescending(item => item.Timestamp)
            .ToList();
        return TrimBounded(ordered);
    }

    private static AgentActivityMessage[] TrimBounded(List<AgentActivityMessage> messages)
    {
        if (messages.Count <= MAX_STORED_MESSAGES)
        {
            return messages.ToArray();
        }

        var excess = messages.Count - MAX_STORED_MESSAGES;
        for (var i = messages.Count - 1; i >= 0 && excess > 0; i--)
        {
            if (messages[i].Attention == AgentActivityAttention.ActionRequired)
            {
                continue;
            }

            messages.RemoveAt(i);
            excess--;
        }

        return messages.ToArray();
    }

    private static bool IsPersistenceFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException;
    }

    [Singleton<IAgentActivityService>]
    internal static IAgentActivityService AsContract(AgentActivityService service)
    {
        return service;
    }
}