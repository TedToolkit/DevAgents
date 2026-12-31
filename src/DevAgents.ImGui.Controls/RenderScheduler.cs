// -----------------------------------------------------------------------
// <copyright file="RenderScheduler.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using Hexa.NET.SDL3;

namespace DevAgents.ImGui.Controls;

/// <summary>Coalesces invalidations from any thread into a single SDL wakeup.</summary>
public sealed class RenderScheduler
{
    private readonly Lock _gate = new();

    private uint _event;

    private volatile bool _pending;

    internal bool Pending
    {
        get
        {
            return _pending;
        }
    }

    public void RequestFrame()
    {
        lock (_gate)
        {
            if (_event == 0 || _pending)
            {
                return;
            }

            _pending = true;
            var wake = new SDLEvent() { Type = _event, };

            // The bounded wait also observes Pending if the SDL event queue is full.
            SDL.PushEvent(ref wake);
        }
    }

    internal void Start()
    {
        lock (_gate)
        {
            _event = SDL.RegisterEvents(1);
            if (_event == 0)
            {
                throw new InvalidOperationException(SDL.GetErrorS());
            }
        }
    }

    internal bool IsWake(uint type)
    {
        return type == _event;
    }

    internal void Acknowledge()
    {
        // Clear before draining the queue so a concurrent post schedules the next pass.
        _pending = false;
    }

    internal void Stop()
    {
        lock (_gate)
        {
            _event = 0;
            _pending = false;
        }
    }
}