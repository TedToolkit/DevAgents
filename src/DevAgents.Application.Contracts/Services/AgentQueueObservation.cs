// -----------------------------------------------------------------------
// <copyright file="AgentQueueObservation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Application.Contracts.Services;

/// <summary>Observes capacity waits for one asynchronous operation, including nested agent calls.</summary>
public sealed class AgentQueueObservation : IDisposable
{
    private static readonly AsyncLocal<Action<bool>?> _current = new();

    private readonly Action<bool>? _parent = _current.Value;

    private Action<bool>? _changed;

    public AgentQueueObservation(Action<bool> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        _changed = changed;
        _current.Value = Notify;
    }

    public static void Report(bool waiting)
    {
        _current.Value?.Invoke(waiting);
    }

    public void Dispose()
    {
        _changed = null;
        _current.Value = _parent;
    }

    private void Notify(bool waiting)
    {
        _changed?.Invoke(waiting);
    }
}