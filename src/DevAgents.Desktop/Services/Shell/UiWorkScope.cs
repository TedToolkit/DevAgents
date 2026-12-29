// -----------------------------------------------------------------------
// <copyright file="UiWorkScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

/// <summary>Gives short UI or render work one priority step on a busy Windows desktop.</summary>
internal sealed class UiWorkScope : IDisposable
{
    private Thread? _thread;

    public UiWorkScope()
        : this(Thread.CurrentThread)
    {
    }

    internal UiWorkScope(Thread thread)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || thread.Priority != ThreadPriority.Normal)
            {
                return;
            }

            thread.Priority = ThreadPriority.AboveNormal;
            _thread = thread;
        }
        catch (ThreadStateException)
        {
            // A compositor thread can exit between discovery and scheduling.
        }
    }

    internal bool IsActive
    {
        get
        {
            return _thread is not null;
        }
    }

    public void Dispose()
    {
        var thread = _thread;
        _thread = null;
        try
        {
            if (thread?.Priority == ThreadPriority.AboveNormal)
            {
                thread.Priority = ThreadPriority.Normal;
            }
        }
        catch (ThreadStateException)
        {
            // The dedicated renderer can exit before its last batch completes.
        }
    }
}