// -----------------------------------------------------------------------
// <copyright file="ActivityTicker.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class ActivityTicker(RenderScheduler scheduler) : IDisposable
{
    private readonly Timer _timer = new(_ => scheduler.RequestFrame());

    private readonly Queue<AgentActivityMessage> _queue = [];

    private AgentActivityState? _previous;

    private DateTimeOffset _next;

    public AgentActivityMessage? Current { get; private set; }

    public void Update(AgentActivityState state, bool paused)
    {
        var now = DateTimeOffset.UtcNow;
        if (!ReferenceEquals(_previous, state))
        {
            var last = _previous?.Messages is [var previous, ..] ? previous.Id : (Guid?)null;
            _previous = state;
            var latest = state.Messages.Count == 0 ? null : state.Messages[0];
            if (latest is null || Current is null || !state.Messages.Any(m => m.Id == Current.Id))
            {
                _queue.Clear();
                Current = latest;
                _next = now.AddSeconds(3);
            }
            else if (last != latest.Id)
            {
                _queue.Enqueue(latest);
            }
            else
            {
                Current = state.Messages.First(m => m.Id == Current.Id);
            }
        }

        if (Current is null)
        {
            return;
        }

        if (!paused && now >= _next && _queue.Count > 0)
        {
            var next = _queue.Count > 4 ? _queue.Last() : _queue.Dequeue();
            if (_queue.Count > 4)
            {
                _queue.Clear();
            }

            Current = state.Messages.FirstOrDefault(m => m.Id == next.Id) ?? state.Messages[0];
            _next = now.AddSeconds(3);
        }

        // One shot only. A static timestamp must not keep the whole workspace rendering.
        var age = now - Current.Timestamp;
        var delay = age.TotalMinutes < 1 ? 15_000 - (age.TotalMilliseconds % 15_000)
            : 60_000 - (age.TotalMilliseconds % 60_000);
        if (!paused && _queue.Count > 0)
        {
            delay = Math.Min(delay, (_next - now).TotalMilliseconds);
        }

        _timer.Change(Math.Max(100, (int)delay), Timeout.Infinite);
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}