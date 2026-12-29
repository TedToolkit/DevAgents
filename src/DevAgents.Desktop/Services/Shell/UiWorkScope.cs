// -----------------------------------------------------------------------
// <copyright file="UiWorkScope.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace DevAgents.Desktop.Services;

/// <summary>Gives short, synchronous UI work one priority step on a busy Windows desktop.</summary>
internal sealed class UiWorkScope : IDisposable
{
    private Thread? _thread;

    public UiWorkScope()
    {
        if (!OperatingSystem.IsWindows() || Thread.CurrentThread.Priority != ThreadPriority.Normal)
        {
            return;
        }

        _thread = Thread.CurrentThread;
        _thread.Priority = ThreadPriority.AboveNormal;
    }

    public void Dispose()
    {
        var thread = _thread;
        _thread = null;
        if (thread?.Priority != ThreadPriority.AboveNormal)
        {
            return;
        }

        thread.Priority = ThreadPriority.Normal;
    }
}