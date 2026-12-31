// -----------------------------------------------------------------------
// <copyright file="Navigation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.ImGui.Models;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812", Justification = "Constructed by AddImGuiDesktop through DI.")]
internal sealed class Navigation
{
    private readonly Stack<Location> _back = [];

    private readonly Stack<Location> _forward = [];

    public Location Current { get; private set; } = new();

    public bool CanBack
    {
        get
        {
            return _back.Count > 0;
        }
    }

    public bool CanForward
    {
        get
        {
            return _forward.Count > 0;
        }
    }

    public void Reset()
    {
        _back.Clear();
        _forward.Clear();
        Current = new();
    }

    public void Go(Location location)
    {
        if (Current == location)
        {
            return;
        }

        _back.Push(Current);
        _forward.Clear();
        Current = location;
    }

    public void Back()
    {
        if (!_back.TryPop(out var previous))
        {
            return;
        }

        _forward.Push(Current);
        Current = previous;
    }

    public void Forward()
    {
        if (!_forward.TryPop(out var next))
        {
            return;
        }

        _back.Push(Current);
        Current = next;
    }
}